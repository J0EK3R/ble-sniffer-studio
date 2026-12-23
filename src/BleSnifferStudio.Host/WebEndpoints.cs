// Web UI plumbing of the listener: login page, session guard, Origin rule for the Blazor circuit and file downloads.
//
// Order of the pipeline (see StudioApp): /mcp and /healthz are answered by McpHttp first (bearer token), then this
// guard decides for everything else. Nothing but /login (and /logout) is reachable without a valid session cookie:
// pages, static framework files, the /_blazor circuit and downloads.

using System.Net;
using System.Text.RegularExpressions;
using BleSnifferStudio.UI;
using Microsoft.AspNetCore.Http;

namespace BleSnifferStudio.Host;

/// <summary>
/// Middleware and endpoints of the web UI.
/// </summary>
public sealed partial class WebEndpoints(WebAuth auth, string recordDir)
{
    // A recording file name as the recorder creates it; nothing else is ever served.
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,200}\.(pcapng|pcap)$")]
    private static partial Regex FileName();

    /// <summary>
    /// Session guard in front of the Blazor endpoints.
    /// </summary>
    public async Task GuardAsync(HttpContext ctx, RequestDelegate next)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (path == "/login")
        {
            await LoginAsync(ctx);
            return;
        }

        if (path == "/logout")
        {
            await LogoutAsync(ctx);
            return;
        }

        if (!auth.CookieValid(ctx.Request.Cookies[WebAuth.CookieName]))
        {
            await DenyAsync(ctx);
            return;
        }

        // CSWSH / DNS rebinding guard for the circuit: a browser supplied Origin must name this host
        if (path.StartsWith("/_blazor", StringComparison.Ordinal) && !OriginOk(ctx.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(ctx);
    }

    /// <summary>
    /// Serves a recording as a download (after the guard).
    /// </summary>
    public IResult Download(string file)
    {
        // exact file names only: no separators, no dots-only names, must be a regular file inside the record dir
        var full = Path.GetFullPath(Path.Combine(recordDir, file));
        var dir = Path.GetFullPath(recordDir);
        if (!FileName().IsMatch(file) || file.Contains("..", StringComparison.Ordinal) || Path.GetDirectoryName(full) != dir.TrimEnd(Path.DirectorySeparatorChar)
            || !File.Exists(full))
        {
            return Results.NotFound();
        }

        return Results.File(full, "application/octet-stream", file);
    }

    private async Task DenyAsync(HttpContext ctx)
    {
        var wantsPage = HttpMethods.IsGet(ctx.Request.Method) && !ctx.Request.Path.StartsWithSegments("/_blazor")
            && !ctx.Request.Path.StartsWithSegments("/_framework") && !ctx.Request.Path.StartsWithSegments("/download");
        if (wantsPage)
        {
            ctx.Response.Redirect("/login");
        }
        else
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await ctx.Response.WriteAsync("unauthorized");
        }
    }

    private async Task LoginAsync(HttpContext ctx)
    {
        if (!auth.Required || (HttpMethods.IsGet(ctx.Request.Method) && auth.CookieValid(ctx.Request.Cookies[WebAuth.CookieName])))
        {
            ctx.Response.Redirect("/");
            return;
        }

        if (HttpMethods.IsGet(ctx.Request.Method))
        {
            await PageAsync(ctx, StatusCodes.Status200OK, null);
            return;
        }

        if (!HttpMethods.IsPost(ctx.Request.Method))
        {
            ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        if (!OriginOk(ctx.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var client = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (auth.IsThrottled(client))
        {
            await PageAsync(ctx, StatusCodes.Status429TooManyRequests, "Too many failed attempts, wait a minute.");
            return;
        }

        var form = await ctx.Request.ReadFormAsync();
        if (!auth.TokenMatches(form["token"].ToString()))
        {
            auth.RecordFailure(client);
            await PageAsync(ctx, StatusCodes.Status401Unauthorized, "Wrong token.");
            return;
        }

        ctx.Response.Cookies.Append(WebAuth.CookieName, auth.IssueCookie(), new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = WebAuth.Lifetime, IsEssential = true,
        });
        ctx.Response.Redirect("/", false);
    }

    private async Task LogoutAsync(HttpContext ctx)
    {
        if (HttpMethods.IsPost(ctx.Request.Method) && OriginOk(ctx.Request))
        {
            ctx.Response.Cookies.Delete(WebAuth.CookieName, new CookieOptions { Path = "/" });
        }

        ctx.Response.Redirect("/login");
        await Task.CompletedTask;
    }

    // Origin, if the browser sent one, must be this server (same rule as /mcp).
    private static bool OriginOk(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Origin", out var origin) || origin.Count == 0)
        {
            return true;
        }

        var text = origin[0] ?? "";
        var start = text.IndexOf("//", StringComparison.Ordinal);
        var host = start < 0 ? "" : text[(start + 2)..];
        return host == request.Headers.Host.ToString();
    }

    private static async Task PageAsync(HttpContext ctx, int status, string? error)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        var message = error is null ? "" : $"<div class=\"error\">{WebUtility.HtmlEncode(error)}</div>";
        await ctx.Response.WriteAsync($$"""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="color-scheme" content="light dark"><title>ble-sniffer-studio login</title><style>{{UiAssets.Css}}</style></head>
            <body><form class="login" method="post" action="/login"><h2>ble-sniffer-studio</h2>
            <label for="token" class="muted">Access token</label>
            <input id="token" name="token" type="password" autocomplete="current-password" autofocus required>
            {{message}}<button class="primary" type="submit">Log in</button></form></body></html>
            """);
    }
}
