// Autofac module of the HTTP listener and its handlers.

using Autofac;
using BleSnifferStudio.Config;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Registers the MCP handler, the web endpoints, the listener and its shutdown step; nothing when MCP is off (the
/// listener always carries /mcp).
/// </summary>
/// <param name="settings">Effective settings.</param>
public sealed class WebModule(Settings settings) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        if (!settings.Mcp.Enabled)
        {
            return;
        }

        var token = settings.NoAuth ? null : settings.McpToken;
        builder.Register(c => new McpHttp(c.Resolve<Mcp.McpDispatcher>(), token)).AsSelf().SingleInstance();
        // one cached identity of this computer for the host rule; tests register their own IHostIdentity
        builder.Register(c => new WebAuth(token, settings.Web.RequireLogin,
            identity: c.ResolveOptional<IHostIdentity>() ?? new SystemHostIdentity(watchNetwork: true))).AsSelf().SingleInstance();
        builder.Register(c => new WebEndpoints(c.Resolve<WebAuth>(), Path.GetFullPath(settings.Sniffer.RecordDir), c.Resolve<TokenService>())).AsSelf().SingleInstance();
        // Externally owned: the shutdown step stops the listener first, then disposes it.
        builder.RegisterType<WebServer>().AsSelf().SingleInstance().ExternallyOwned();
        builder.Register(c =>
        {
            var web = c.Resolve<WebServer>();
            return new ShutdownStep("web server", ShutdownOrder.Web, () => web.StopAsync());
        }).AsSelf();
    }
}
