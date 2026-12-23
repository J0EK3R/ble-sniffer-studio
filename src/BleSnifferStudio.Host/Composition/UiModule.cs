// Autofac module of what the Razor UI works with.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Mqtt;
using BleSnifferStudio.UI;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// The bound port of the listener, known once the web server has started (0 before and without a listener).
/// </summary>
public sealed class ListenerState
{
    /// <summary>
    /// The bound MCP / web port.
    /// </summary>
    public int Port { get; set; }
}

/// <summary>
/// Registers the <see cref="StudioContext"/> every page receives (browser circuits and the desktop window share the
/// engine and the activity feed through it) and the pieces it is made of.
/// </summary>
/// <param name="settings">Effective settings.</param>
public sealed class UiModule(Settings settings) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<ListenerState>().AsSelf().SingleInstance();
        builder.Register(c => new ConfigFileSaver(ConfigPath(c))).As<IStartupConfigSaver>().SingleInstance();
        // Built when first needed, which is after the listener is bound: the facts contain the port.
        builder.Register(c =>
        {
            var mqtt = c.ResolveOptional<MqttPublisher>();
            return new StudioContext(c.Resolve<SnifferEngine>(), c.Resolve<ActivityLog>(), Info(c), mqtt is null ? null : mqtt.Status,
                c.Resolve<IStartupConfigSaver>());
        }).AsSelf().SingleInstance();
    }

    // Config file the UI saves to.
    private string ConfigPath(IComponentContext c) => c.Resolve<StudioOptions>().ConfigPath ?? settings.ConfigFile ?? Path.Combine(settings.DataDir ?? ".", StudioPaths.ConfigFileName);

    // The facts of the status page.
    private StudioInfoView Info(IComponentContext c)
    {
        var configPath = ConfigPath(c);
        var port = c.Resolve<ListenerState>().Port;
        var host = settings.Mcp.Host;
        var web = port != 0 && settings.Web.Enabled;
        var note = !settings.Mcp.Enabled ? "No listener (MCP is off)." : web ? $"Listening on {host}:{port} (MCP and web UI)." : $"Listening on {host}:{port} (MCP only).";
        return new StudioInfoView(settings.Mcp.Enabled ? $"http://{host}:{port}/mcp" : null, settings.McpToken is not null && !settings.NoAuth, note,
            Path.GetFullPath(settings.Sniffer.RecordDir), File.Exists(configPath) ? Path.GetFullPath(configPath) : null);
    }
}
