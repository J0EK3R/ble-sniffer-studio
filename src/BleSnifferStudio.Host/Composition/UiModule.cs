// Autofac module of what the Razor UI works with.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;
using Microsoft.Extensions.Logging;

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
        builder.RegisterType<LoginCodes>().AsSelf().SingleInstance();
        // the same token file the loader may have created: the data directory is the single place
        builder.Register(c =>
        {
            var listener = c.Resolve<ListenerState>(); // the port is known once the listener is bound
            return new TokenService(settings, ConfigPath(c), settings.DataDir is null ? null : new TokenStore(settings.DataDir), c.ResolveOptional<WebAuth>(),
                c.ResolveOptional<McpHttp>(), c.Resolve<LoginCodes>(), c.Resolve<ILoggerFactory>().CreateLogger("token"), () => listener.Port);
        }).AsSelf().As<ITokenAccess>().SingleInstance();
        builder.Register(c => new ConfigFileSaver(ConfigPath(c))).As<IStartupConfigSaver>().SingleInstance();
        builder.Register(c => new SettingsService(settings, ConfigPath(c), c.Resolve<SnifferEngine>(), c.Resolve<MqttHost>(),
            c.Resolve<MqttConnectionSource>(), c.Resolve<ILoggerFactory>().CreateLogger("settings")))
            .AsSelf().As<ISettingsAccess>().SingleInstance();
        // firmware update: the real release source and drive scan; the simulation module replaces both
        builder.Register(c => new GitHubReleaseSource(StudioInfo.Version)).As<IReleaseSource>().SingleInstance();
        builder.RegisterInstance(new Uf2BootDrives()).As<IBootDriveLocator>();
        builder.Register(c => new FirmwareStore(Path.Combine(settings.DataDir ?? Path.Combine(Path.GetTempPath(), StudioPaths.DirectoryName), "firmware"))).AsSelf().SingleInstance();
        builder.Register(c => new FirmwareService(settings, c.Resolve<SnifferEngine>(), c.Resolve<IReleaseSource>(), c.Resolve<IBootDriveLocator>(),
            c.Resolve<FirmwareStore>(), c.Resolve<ActivityLog>(), c.Resolve<ILoggerFactory>().CreateLogger("firmware"), c.ResolveOptional<FlashTimings>()))
            .AsSelf().As<IFirmwareAccess>().SingleInstance();
        // The edit state of the Settings page: one per scope, i.e. one per browser tab (circuit) and one for the desktop window
        builder.RegisterType<SettingsDraft>().AsSelf().InstancePerLifetimeScope();
        builder.RegisterType<SettingsViewState>().AsSelf().InstancePerLifetimeScope();
        // Built when first needed, which is after the listener is bound: the facts contain the port.
        builder.Register(c =>
        {
            return new StudioContext(c.Resolve<SnifferEngine>(), c.Resolve<ActivityLog>(), Info(c), c.Resolve<MqttHost>().Status,
                c.Resolve<IStartupConfigSaver>(), Token: c.Resolve<ITokenAccess>(), Configuration: c.Resolve<ISettingsAccess>(), Firmware: c.Resolve<IFirmwareAccess>());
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
