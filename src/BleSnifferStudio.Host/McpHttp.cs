// HTTP front of the MCP server: /healthz and POST /mcp with Origin guard, bearer auth and body limits.
//
// Mirrors the Python bridge: Origin check first, then the token, then the body framing, so a rejected request
// never reveals more than necessary. The handler is one terminal delegate (no routing framework) to keep the
// exact status codes and bodies under control.

using System.Security.Cryptography;
using System.Text;
using BleSnifferStudio.Mcp;
using Microsoft.AspNetCore.Http;

namespace BleSnifferStudio.Host;

/// <summary>
/// Request handler of the MCP endpoint.
/// </summary>
public sealed class McpHttp(McpDispatcher dispatcher, string? initialToken)
{
    private volatile string? _token = initialToken;

    /// <summary>
    /// Largest accepted request body.
    /// </summary>
    public const int BodyLimit = 256 * 1024;

    // Rejected bodies are read and dropped up to this size so the client can read the answer reliably.
    private const int DrainLimit = 4 * BodyLimit;

    private static readonly byte[] NotFound = Encoding.ASCII.GetBytes("{\"error\":\"not found\"}");
    private static readonly byte[] PostOnly = Encoding.ASCII.GetBytes("{\"error\":\"POST only\"}");

    /// <summary>
    /// Replaces the bearer token (regenerate in the UI): clients with the old one get 401 from now on.
    /// </summary>
    public void SetToken(string? token) => _token = token;

    /// <summary>
    /// Handles one request.
    /// </summary>
    /// <param name="ctx">The HTTP context.</param>
    public async Task HandleAsync(HttpContext ctx)
    {
        var request = ctx.Request;
        var path = request.Path.Value ?? "/";
        if (HttpMethods.IsGet(request.Method))
        {
            await HandleGetAsync(ctx, path);
        }
        else if (HttpMethods.IsPost(request.Method))
        {
            await HandlePostAsync(ctx, path);
        }
        else
        {
            await ReplyAsync(ctx, 405, PostOnly, [("Allow", "POST")]); // every other verb (DELETE, PUT, ...)
        }
    }

    private static Task HandleGetAsync(HttpContext ctx, string path) => path switch
    {
        "/healthz" => ReplyAsync(ctx, 200, "{\"ok\":true}"u8.ToArray()),
        "/mcp" => ReplyAsync(ctx, 405, PostOnly, [("Allow", "POST")]),
        _ => ReplyAsync(ctx, 404, NotFound),
    };

    private async Task HandlePostAsync(HttpContext ctx, string path)
    {
        if (path != "/mcp")
        {
            await ReplyAsync(ctx, 404, NotFound);
            return;
        }

        if (!OriginOk(ctx.Request))
        {
            await ReplyAsync(ctx, 403, "{\"error\":\"origin not allowed\"}"u8.ToArray());
            return;
        }

        if (!Authorised(ctx.Request))
        {
            await ReplyAsync(ctx, 401, "{\"error\":\"unauthorized\"}"u8.ToArray(), [("WWW-Authenticate", "Bearer")]);
            return;
        }

        var length = ctx.Request.ContentLength;
        if (length > BodyLimit)
        {
            await DrainAsync(ctx.Request.Body, length.Value, ctx.RequestAborted);
            await ReplyAsync(ctx, 413, "{\"error\":\"request too large\"}"u8.ToArray(), [("Connection", "close")]);
            return;
        }

        var body = await ReadBodyAsync(ctx.Request.Body, length, ctx.RequestAborted);
        if (body is null)
        {
            await ReplyAsync(ctx, 413, "{\"error\":\"request too large\"}"u8.ToArray(), [("Connection", "close")]);
            return;
        }

        var reply = await dispatcher.HandleBodyAsync(body, ctx.RequestAborted);
        await ReplyAsync(ctx, reply.Status, reply.Body is null ? [] : Encoding.UTF8.GetBytes(reply.Body));
    }

    // DNS rebinding guard: a browser supplied Origin must name the requested host (netloc equals Host header).
    private static bool OriginOk(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Origin", out var origin) || origin.Count == 0)
        {
            return true; // not a browser request
        }

        return NetLoc(origin[0] ?? "") == request.Headers.Host.ToString();
    }

    // The authority part of a URL (what Python's urlparse calls netloc); empty if there is none.
    private static string NetLoc(string url)
    {
        var start = url.IndexOf("//", StringComparison.Ordinal);
        if (start < 0)
        {
            return "";
        }

        var rest = url[(start + 2)..];
        var end = rest.IndexOfAny(['/', '?', '#']);
        return end < 0 ? rest : rest[..end];
    }

    // Bearer token check in constant time (hashing equalises the lengths); no token configured = auth off.
    private bool Authorised(HttpRequest request)
    {
        if (_token is not { } token)
        {
            return true;
        }

        var header = request.Headers.Authorization.ToString();
        var supplied = header.StartsWith("bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : "";
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(supplied)), SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    // Reads the body; null if it exceeds the limit (only possible without Content-Length, i.e. chunked).
    private static async Task<byte[]?> ReadBodyAsync(Stream stream, long? length, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            buffer.Write(chunk, 0, read);
            if (buffer.Length > BodyLimit)
            {
                await DrainAsync(stream, DrainLimit, ct);
                return null;
            }

            if (length is { } n && buffer.Length >= n)
            {
                return buffer.ToArray();
            }
        }
    }

    // Reads and drops up to DrainLimit bytes of a rejected body.
    private static async Task DrainAsync(Stream stream, long length, CancellationToken ct)
    {
        var remaining = Math.Min(length, DrainLimit);
        var chunk = new byte[64 * 1024];
        while (remaining > 0)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(remaining, chunk.Length)), ct);
            if (read == 0)
            {
                return; // client went away
            }

            remaining -= read;
        }
    }

    // Complete response, always with Content-Length so keep-alive stays safe.
    private static async Task ReplyAsync(HttpContext ctx, int status, byte[] body, (string Name, string Value)[]? headers = null)
    {
        var response = ctx.Response;
        response.StatusCode = status;
        foreach (var (name, value) in headers ?? [])
        {
            response.Headers[name] = value;
        }

        if (status != 202)
        {
            response.ContentType = "application/json";
        }

        response.ContentLength = body.Length;
        if (body.Length > 0)
        {
            await response.Body.WriteAsync(body, ctx.RequestAborted);
        }
    }
}
