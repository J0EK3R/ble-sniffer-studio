// Web UI plumbing of the listener: login page, session guard, Origin rule for the Blazor circuit and file downloads.
//
// Order of the pipeline (see StudioApp): /mcp and /healthz are answered by McpHttp first (bearer token), then this
// guard decides for everything else. With the login switched on nothing but /login (and /logout) and the two favicon
// files is reachable without a valid session cookie; closed are pages, static framework files, the /_blazor circuit
// and downloads. With the login switched off (the default) the same applies only to requests whose Host is not one a
// person types on the LAN (DNS rebinding protection, see RequestHardening.OpenLoginHost); all others are open.
// The Origin rule for the circuit and for every state-changing post is independent of the switch.

using System.Net;
using System.Text.RegularExpressions;
using BleSnifferStudio.UI;
using Microsoft.AspNetCore.Http;

namespace BleSnifferStudio.Host;

/// <summary>
/// Middleware and endpoints of the web UI.
/// </summary>
public sealed partial class WebEndpoints(WebAuth auth, string recordDir, TokenService tokens)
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

        // the app icon belongs to the login page too: exactly these two embedded files are open, nothing by pattern
        if (path is "/favicon.svg" or "/favicon.ico")
        {
            await FaviconAsync(ctx, path == "/favicon.svg");
            return;
        }

        if (path == "/logout")
        {
            await LogoutAsync(ctx);
            return;
        }

        if (!Authenticated(ctx))
        {
            await DenyAsync(ctx);
            return;
        }

        if (path == "/settings/token/regenerate")
        {
            await RegenerateAsync(ctx);
            return;
        }

        if (path == "/settings/access/login")
        {
            await SwitchAccessAsync(ctx);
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

    // True when the request needs no login (login off, trusted Host) or carries a valid session cookie.
    private bool Authenticated(HttpContext ctx) => auth.Authenticated(ctx.Request.Cookies[WebAuth.CookieName], ctx.Request.Headers.Host.ToString());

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

    // The embedded app icon; the same public bytes for everybody, so the browser may keep them for a day.
    private static async Task FaviconAsync(HttpContext ctx, bool svg)
    {
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        var bytes = svg ? UiAssets.FaviconSvg : UiAssets.FaviconIco;
        ctx.Response.ContentType = svg ? "image/svg+xml" : "image/x-icon";
        ctx.Response.ContentLength = bytes.Length;
        ctx.Response.Headers.CacheControl = "public, max-age=86400";
        if (HttpMethods.IsGet(ctx.Request.Method))
        {
            await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted);
        }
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
        // nothing to log in for (login off and a trusted Host, or no token at all), or already logged in
        if (!auth.NeedsLogin(ctx.Request.Headers.Host.ToString()) || (HttpMethods.IsGet(ctx.Request.Method) && Authenticated(ctx)))
        {
            ctx.Response.Redirect("/");
            return;
        }

        if (HttpMethods.IsGet(ctx.Request.Method))
        {
            // the code is only shown to the form, never consumed by a GET: link previewers and scanners would burn it
            await PageAsync(ctx, StatusCodes.Status200OK, null, ctx.Request.Query["code"].ToString(), !auth.Required);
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
        var code = form["code"].ToString();
        // a login code (single use) or the token itself; both count against the same failure limit
        var accepted = code.Length > 0 ? tokens.Codes.TryConsume(code) : auth.TokenMatches(form["token"].ToString());
        if (!accepted)
        {
            auth.RecordFailure(client);
            await PageAsync(ctx, StatusCodes.Status401Unauthorized, code.Length > 0 ? "The login link is invalid, used or expired." : "Wrong token.");
            return;
        }

        SetCookie(ctx);
        ctx.Response.Redirect("/", false);
    }

    // The session cookie: not readable by scripts, never sent cross-site.
    private void SetCookie(HttpContext ctx) => ctx.Response.Cookies.Append(WebAuth.CookieName, auth.IssueCookie(), new CookieOptions
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = WebAuth.Lifetime, IsEssential = true,
    });

    // POST /settings/token/regenerate: replaces the stored token and keeps this browser logged in. Needs the session
    // (the guard checked it), an Origin header naming this host and the one-time ticket of the form (CSRF protection).
    private async Task RegenerateAsync(HttpContext ctx)
    {
        if (!Authenticated(ctx))
        {
            await DenyAsync(ctx);
            return;
        }

        if (!HttpMethods.IsPost(ctx.Request.Method))
        {
            ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        if (!ctx.Request.Headers.ContainsKey("Origin") || !OriginOk(ctx.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden; // a form post of this page always carries its Origin
            return;
        }

        var form = await ctx.Request.ReadFormAsync();
        if (!tokens.RedeemTicket(form["ticket"].ToString()) || !tokens.View().CanRegenerate)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        tokens.RegenerateNow();
        SetCookie(ctx); // signed with the new token: this browser stays logged in, all others are out
        ctx.Response.Redirect("/settings/access/token?regenerated=1", false);
    }

    // POST /settings/access/login (form fields ticket and required=true|false): switches the web login on or off. The guard has
    // already demanded a valid session when the login is on, so only a logged-in browser can switch it off. Needs the
    // Origin header of the own page and the one-time ticket (CSRF protection). The setting is written to the config file
    // first; only when that worked the running state changes, so a failed save never leaves a different state running.
    // Switching on gives this browser its session cookie, so it is not locked out by its own click.
    private async Task SwitchAccessAsync(HttpContext ctx)
    {
        if (!HttpMethods.IsPost(ctx.Request.Method))
        {
            ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        if (!ctx.Request.Headers.ContainsKey("Origin") || !OriginOk(ctx.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden; // a form post of this page always carries its Origin
            return;
        }

        var form = await ctx.Request.ReadFormAsync();
        if (!tokens.RedeemTicket(form["ticket"].ToString()) || !auth.Available)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var required = string.Equals(form["required"].ToString(), "true", StringComparison.OrdinalIgnoreCase);
        try
        {
            tokens.SetLoginRequired(required);
        }
        catch (InvalidOperationException)
        {
            ctx.Response.StatusCode = StatusCodes.Status409Conflict; // forced by --require-login
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BleSnifferStudio.Config.ConfigFileException)
        {
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError; // the config file could not be written: nothing changed
            await ctx.Response.WriteAsync("the setting could not be saved");
            return;
        }

        if (required)
        {
            SetCookie(ctx);
        }

        ctx.Response.Redirect(required ? "/settings/access/token?access=on" : "/settings/access/token?access=off", false);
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

    // The login page; hostNote explains why a page asks for the token although the login is switched off.
    private static async Task PageAsync(HttpContext ctx, int status, string? error, string? code = null, bool hostNote = false)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        var message = error is null ? "" : $"<div class=\"error\">{WebUtility.HtmlEncode(error)}</div>";
        var note = hostNote ? "<p class=\"muted\">The login is off, but not for this address: use the IP address or the host name of the computer.</p>" : "";
        // with a login link the form carries the code instead of asking for the token
        var field = string.IsNullOrEmpty(code)
            ? "<label for=\"token\" class=\"muted\">Access token</label><input id=\"token\" name=\"token\" type=\"password\" autocomplete=\"current-password\" autofocus required>"
            : $"<p class=\"muted\">You opened a one-time login link.</p><input type=\"hidden\" name=\"code\" value=\"{WebUtility.HtmlEncode(code)}\">";
        await ctx.Response.WriteAsync($$"""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="color-scheme" content="light dark"><script>{{UiAssets.ThemeBootstrap}}</script><style>{{UiAssets.EarlyCss}}</style><title>ble-sniffer-studio login</title>{{UiAssets.FaviconLinks}}<style>{{UiAssets.Css}}</style></head>
            <body><form class="login" method="post" action="/login"><h2>ble-sniffer-studio</h2>
            {{note}}{{field}}
            {{message}}<button class="primary" type="submit">Log in</button></form></body></html>
            """);
    }
}
