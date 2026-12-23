// JSON-RPC 2.0 layer of the MCP server: transport independent, takes the request body and returns status + body.
//
// Supported subset: initialize, ping, tools/list, tools/call and notifications (ignored). Protocol problems become
// JSON-RPC errors, tool failures become results with isError = true so the model can read and correct them.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Mcp;

/// <summary>
/// Answer of the dispatcher: HTTP status and optional JSON body.
/// </summary>
/// <param name="Status">HTTP status (200, 202 or 400).</param>
/// <param name="Body">JSON text, null for 202.</param>
public sealed record McpReply(int Status, string? Body);

/// <summary>
/// Handles MCP JSON-RPC messages for one <see cref="ToolContext"/>.
/// </summary>
public sealed class McpDispatcher
{
    /// <summary>
    /// Protocol versions the server speaks; the first is the preferred one.
    /// </summary>
    public static readonly string[] SupportedProtocols = ["2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>
    /// Usage hints sent in the initialize answer.
    /// </summary>
    public const string Instructions =
        "Controls a BLE / XN297L sniffer dongle and reads what it captured. Frames in the ring buffer have a " +
        "monotonic `seq`. Race-free test pattern: take status.buffer.last_seq (or the seq of `mark`) BEFORE " +
        "sending a stimulus, then call wait_for(filter, since=<that seq>). Timestamps `t` are UTC epoch ms; " +
        "`d` is device time in microseconds (exact spacing). Use get_frames with `since`=next_seq to page.";

    /// <summary>
    /// Added to the usage hints when several dongles are configured.
    /// </summary>
    public const string MultiInstructions =
        " Several dongles are configured: list_dongles shows them; the optional `dongle` argument selects one, without it control " +
        "tools act on all dongles. Frames carry `dongle`; `seq` is one merged order, the same frame heard by two dongles is stored once.";

    private const int ParseError = -32700;
    private const int InvalidRequest = -32600;
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;
    private const int InternalError = -32603;

    private readonly ToolContext _context;
    private readonly Dictionary<string, ToolDefinition> _tools;
    private readonly ILogger _log;
    private readonly string _instructions;

    /// <summary>
    /// Creates a dispatcher serving the standard tool set.
    /// </summary>
    /// <param name="context">Engine, limits and MQTT provider the tools work on.</param>
    /// <param name="log">Logger.</param>
    public McpDispatcher(ToolContext context, ILogger log)
    {
        _context = context;
        _log = log;
        // the three dissection tools are appended after the 16 original ones; without dissection the list is the original one
        var classic = (IReadOnlyList<ToolDefinition>)[.. Tools.Build(), .. context.Engine.Dissection is null ? [] : DissectionTools.Build()];
        // several dongles: the same tools with an optional 'dongle' argument, and list_dongles at the end
        Definitions = context.Engine.IsMulti ? [.. Tools.ForSeveralDongles(classic, context.Engine.DongleIds), Tools.ListDonglesTool()] : classic;
        _instructions = context.Engine.IsMulti ? Instructions + MultiInstructions : Instructions;
        _tools = Definitions.ToDictionary(t => t.Name);
    }

    /// <summary>
    /// The tools in listing order.
    /// </summary>
    public IReadOnlyList<ToolDefinition> Definitions { get; }

    /// <summary>
    /// Raised after every tool call.
    /// </summary>
    public event Action<ToolCallRecord>? ToolCalled;

    /// <summary>
    /// Handles one HTTP body (single message or batch).
    /// </summary>
    /// <param name="raw">The raw request body.</param>
    /// <param name="ct">Cancelled when the client goes away.</param>
    public async Task<McpReply> HandleBodyAsync(ReadOnlyMemory<byte> raw, CancellationToken ct)
    {
        JsonNode? message;
        try
        {
            message = JsonNode.Parse(new UTF8Encoding(false, true).GetString(raw.Span));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return new McpReply(400, Json.Dumps(Error(null, ParseError, "invalid JSON")));
        }

        if (message is JsonArray batch)
        {
            if (batch.Count == 0)
            {
                return new McpReply(400, Json.Dumps(Error(null, InvalidRequest, "empty batch")));
            }

            var responses = new JsonArray();
            foreach (var item in batch)
            {
                if (await HandleMessageAsync(item, ct) is { } response)
                {
                    responses.Add(response);
                }
            }

            return responses.Count == 0 ? new McpReply(202, null) : new McpReply(200, Json.Dumps(responses));
        }

        return await HandleMessageAsync(message, ct) is { } single ? new McpReply(200, Json.Dumps(single)) : new McpReply(202, null);
    }

    /// <summary>
    /// Handles one JSON-RPC message; null for notifications and client responses.
    /// </summary>
    /// <param name="message">Parsed message.</param>
    /// <param name="ct">Cancellation.</param>
    public async Task<JsonObject?> HandleMessageAsync(JsonNode? message, CancellationToken ct)
    {
        if (message is not JsonObject obj || obj["jsonrpc"] is not JsonValue v || !v.TryGetValue<string>(out var version) || version != "2.0")
        {
            return Error(null, InvalidRequest, "not a JSON-RPC 2.0 message");
        }

        if (!obj.ContainsKey("method") || !obj.ContainsKey("id"))
        {
            return null; // client response or notification: nothing to answer
        }

        var id = obj["id"]?.DeepClone();
        var parameters = obj["params"] ?? new JsonObject();
        if (parameters is JsonValue { } pv && pv.TryGetValue<bool>(out var flag) && !flag)
        {
            parameters = new JsonObject(); // Python treats falsy params as empty
        }

        if (obj["method"] is not JsonValue mv || !mv.TryGetValue<string>(out var method) || parameters is not JsonObject paramObj)
        {
            return Error(id, InvalidRequest, "method must be a string and params an object");
        }

        try
        {
            var result = await DispatchAsync(method, paramObj, ct);
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        }
        catch (RpcException ex)
        {
            return Error(id, ex.Code, ex.Message);
        }
        catch (OperationCanceledException)
        {
            throw; // client disconnected or shutdown: no answer needed
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "unexpected error in {Method}", method);
            return Error(id, InternalError, "internal error");
        }
    }

    // Routes one request to its handler.
    private async Task<JsonNode> DispatchAsync(string method, JsonObject p, CancellationToken ct)
    {
        switch (method)
        {
            case "initialize":
                var wanted = p["protocolVersion"] is JsonValue w && w.TryGetValue<string>(out var s) ? s : null;
                return new JsonObject
                {
                    ["protocolVersion"] = wanted is not null && SupportedProtocols.Contains(wanted) ? wanted : SupportedProtocols[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = StudioInfo.Name, ["version"] = StudioInfo.Version },
                    ["instructions"] = _instructions,
                };
            case "ping":
                return new JsonObject();
            case "tools/list":
                return new JsonObject { ["tools"] = new JsonArray(Definitions.Select(t => (JsonNode)t.ToJson()).ToArray()) };
            case "tools/call":
                return await CallToolAsync(p, ct);
            default:
                throw new RpcException(MethodNotFound, $"method not found: {method}");
        }
    }

    // tools/call: validate, run the handler and wrap the answer.
    private async Task<JsonNode> CallToolAsync(JsonObject p, CancellationToken ct)
    {
        var name = p["name"] is JsonValue nv && nv.TryGetValue<string>(out var n) ? n : null;
        var args = p["arguments"];
        if (args is null || (args is JsonValue av && av.TryGetValue<bool>(out var b) && !b))
        {
            args = new JsonObject(); // missing / falsy arguments mean "none"
        }

        if (name is null || !_tools.TryGetValue(name, out var tool))
        {
            throw new RpcException(InvalidParams, $"unknown tool: {name ?? "None"}");
        }

        var watch = Stopwatch.StartNew();
        JsonNode payload;
        var isError = false;
        try
        {
            SchemaValidator.Validate(tool.Schema, args);
            payload = await tool.Handler(_context, (JsonObject)args, ct);
        }
        catch (ToolException ex)
        {
            payload = new JsonObject { ["error"] = ex.Message };
            if (ex.Hint is not null)
            {
                payload["hint"] = ex.Hint;
            }

            isError = true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "tool {Tool} failed", name);
            payload = new JsonObject { ["error"] = $"internal error: {ex.Message}" };
            isError = true;
        }

        _log.LogInformation("tool {Tool} {State} in {Ms} ms", name, isError ? "failed" : "ok", watch.ElapsedMilliseconds);
        ToolCalled?.Invoke(new ToolCallRecord(name, watch.ElapsedMilliseconds, isError, DateTimeOffset.UtcNow));
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = Json.Dumps(payload) }),
            ["isError"] = isError,
        };
    }

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0", ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    // Protocol level failure carrying its JSON-RPC code.
    private sealed class RpcException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }
}
