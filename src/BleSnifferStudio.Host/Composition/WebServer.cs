// The Kestrel listener: /healthz, /mcp and (optionally) the Blazor web UI, hosted in a child scope of the one container.

using System.Net;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Owns the ASP.NET Core application. Its service provider is a child scope of the application container, so pages
/// and endpoints receive exactly the singletons the engine, MCP and MQTT use; the framework's own services live in
/// the child scope and go away with it.
/// </summary>
public sealed class WebServer(Settings settings, ListenerState listener, McpHttp http, WebEndpoints endpoints, ILifetimeScope root, ILoggerFactory logs)
{
    private WebApplication? _app;

    /// <summary>
    /// The service provider of the running listener (tests compare its instances with those of MCP and MQTT).
    /// </summary>
    internal IServiceProvider? Services => _app?.Services;

    /// <summary>
    /// Binds the port and starts serving.
    /// </summary>
    /// <exception cref="BindException">The port is taken.</exception>
    public async Task StartAsync(CancellationToken ct)
    {
        // content root = the program directory (not the working directory), so wwwroot of a published app is found
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        // the one container: the framework's services are added to a child scope of it; the shared logger factory
        // stays the container's own (registered again so the framework's default factory does not replace it)
        builder.Host.UseServiceProviderFactory(new AutofacChildLifetimeScopeServiceProviderFactory(root,
            b => b.RegisterInstance(logs).As<ILoggerFactory>().ExternallyOwned()));
        var web = settings.Web.Enabled;
        if (web)
        {
            AddDataProtection(builder.Services);
            // the framework adds X-Frame-Options (antiforgery) and CSP frame-ancestors (interactive pages) by itself: off here,
            // RequestHardening sets both while [web] block_embedding is on
            builder.Services.AddAntiforgery(o => o.SuppressXFrameOptionsHeader = true);
            builder.Services.AddLocalization(); // IStringLocalizer<Strings> of the shared UI
            builder.Services.AddRazorComponents().AddInteractiveServerComponents();
            builder.WebHost.UseStaticWebAssets(); // framework scripts (_framework/blazor.web.js) from the build manifest
        }

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = null; // the handler enforces its own 256 KiB limit and answers 413
            k.Listen(ResolveHost(settings.Mcp.Host), settings.Mcp.Port);
        });
        var app = builder.Build();
        var loopbackOnly = RequestHardening.IsLoopback(ResolveHost(settings.Mcp.Host));
        app.Use(async (ctx, next) =>
        {
            RequestHardening.AddHeaders(ctx.Response, settings.Web.BlockEmbedding); // read per response: the switch applies at once
            if (!RequestHardening.HostAllowed(ctx.Request.Headers.Host.ToString(), loopbackOnly))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden; // DNS rebinding: the page names another host
                return;
            }

            await next(ctx);
        });
        // /mcp and /healthz always belong to the MCP handler (bearer token); without the web UI it answers everything
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value;
            if (!web || path is "/mcp" or "/healthz")
            {
                await http.HandleAsync(ctx);
                return;
            }

            await next(ctx);
        });
        if (web)
        {
            app.Use(endpoints.GuardAsync);
            app.UseRequestLocalization(UiRequestCulture.Options(settings)); // the language of the page and of its circuit
            app.UseStaticFiles();
            app.UseAntiforgery();
            app.MapGet("/download/{**file}", (string file) => endpoints.Download(file));
            app.MapRazorComponents<UI.App>().AddInteractiveServerRenderMode(o => o.ContentSecurityFrameAncestorsPolicy = null);
        }

        try
        {
            await app.StartAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            await app.DisposeAsync();
            throw new BindException($"cannot bind MCP port {settings.Mcp.Host}:{settings.Mcp.Port}: {ex.Message}", ex);
        }

        _app = app;
        listener.Port = new Uri(app.Urls.First().Replace("[::]", "localhost").Replace("0.0.0.0", "localhost")).Port;
    }

    // Keys of the antiforgery tokens: kept in the data directory so that a page opened before a restart still works
    // afterwards; without a data directory (tests) they only live in memory.
    private void AddDataProtection(IServiceCollection services)
    {
        var protection = services.AddDataProtection().SetApplicationName("ble-sniffer-studio");
        if (settings.DataDir is null)
        {
            protection.UseEphemeralDataProtectionProvider();
            return;
        }

        var keys = Path.Combine(settings.DataDir, "keys");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(keys);
        }
        else
        {
            Directory.CreateDirectory(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); // private to the user
        }

        protection.PersistKeysToFileSystem(new DirectoryInfo(keys));
        if (OperatingSystem.IsWindows())
        {
            protection.ProtectKeysWithDpapi(); // only this Windows user can read the keys
        }
    }

    /// <summary>
    /// Stops the listener and disposes the application (and with it its child scope).
    /// </summary>
    public async ValueTask StopAsync()
    {
        if (_app is { } app)
        {
            _app = null; // a second call finds nothing to do
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    // Host name or address of the setting as an IP address.
    private static IPAddress ResolveHost(string host) =>
        IPAddress.TryParse(host, out var ip) ? ip : host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? IPAddress.Loopback : Dns.GetHostAddresses(host).First();
}
