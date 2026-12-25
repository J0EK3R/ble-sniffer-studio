// Composition root of the application: builds the one Autofac container from the modules and runs the lifecycle
// (start, ordered shutdown) of engine, MCP (HTTP) server and MQTT. See docs/architecture.md, "Composition".
//
// Kept apart from the command line so tests can build the whole application with a simulated dongle and a
// listener on a free port.

using Autofac;
using Autofac.Extensions.DependencyInjection;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Host.Composition;
using BleSnifferStudio.Mcp;
using BleSnifferStudio.Mqtt;
using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// The MCP port could not be bound.
/// </summary>
public sealed class BindException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// Replaceable parts of the application (tests use a simulated dongle).
/// </summary>
public sealed class StudioOptions
{
    /// <summary>
    /// Creates MQTT connections; default: MQTTnet (tests inject a fake or an in-process broker address).
    /// </summary>
    public IMqttConnectionFactory? MqttConnections { get; init; }

    /// <summary>
    /// Config file the UI saves to (null: <c>ble-sniffer-studio.toml</c> in the current directory).
    /// </summary>
    public string? ConfigPath { get; init; }

    /// <summary>
    /// Engine retry timings (tests shorten them).
    /// </summary>
    public TimeSpan? RetryInitial { get; init; }

    /// <summary>
    /// Maximal engine retry delay.
    /// </summary>
    public TimeSpan? RetryMax { get; init; }

    /// <summary>
    /// Platform modules (serial access, simulation, console logging, desktop services), registered after the
    /// application's own modules so that they replace the defaults.
    /// </summary>
    public IReadOnlyList<Module> Modules { get; init; } = [];
}

/// <summary>
/// The running application: owns the container and the lifecycle; every component comes out of the container.
/// </summary>
public sealed class StudioApp : IAsyncDisposable
{
    private readonly Settings _settings;
    private readonly IContainer _container;
    private readonly ILogger _log;
    private readonly McpDispatcher? _dispatcher;
    private readonly ActivityLog _activity;
    private readonly List<ILifetimeScope> _desktopScopes = [];
    private bool _started;
    private bool _stopped;

    /// <summary>
    /// Builds the container and the components that exist from the start (nothing runs yet).
    /// </summary>
    /// <param name="settings">Effective settings.</param>
    /// <param name="options">Replaceable values and platform modules.</param>
    public StudioApp(Settings settings, StudioOptions? options = null)
    {
        options ??= new StudioOptions();
        _settings = settings;
        var builder = new ContainerBuilder();
        // the application's own modules first, the platform modules last: the last registration of a service wins
        builder.RegisterModule(new CoreModule(settings, options));
        builder.RegisterModule(new DissectionModule());
        builder.RegisterModule(new MqttModule(settings));
        builder.RegisterModule(new McpModule(settings));
        builder.RegisterModule(new UiModule(settings));
        builder.RegisterModule(new WebModule(settings));
        foreach (var module in options.Modules)
        {
            builder.RegisterModule(module);
        }

        _container = builder.Build();
        try
        {
            _log = _container.Resolve<ILoggerFactory>().CreateLogger("studio");
            _activity = _container.Resolve<ActivityLog>();
            Engine = _container.Resolve<SnifferEngine>();
            _dispatcher = _container.ResolveOptional<McpDispatcher>();
        }
        catch
        {
            AbortConstruction(); // the caller gets no StudioApp to stop: do not leak what was created so far
            throw;
        }
    }

    // Disposes what a failed constructor created: the shutdown steps that can still be created (each one on its own: the
    // component that failed may be the one a step needs), run on the thread pool like StopBlocking, then the container.
    // Nothing here may hide the original exception, so failures are swallowed.
    private void AbortConstruction()
    {
        var service = new Autofac.Core.TypedService(typeof(ShutdownStep));
        var steps = new List<ShutdownStep>();
        foreach (var registration in _container.ComponentRegistry.ServiceRegistrationsFor(service))
        {
            try
            {
                steps.Add((ShutdownStep)_container.ResolveComponent(new Autofac.ResolveRequest(service, registration, [])));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // this step cannot be created (its component is the broken one): nothing to dispose for it
            }
        }

        foreach (var step in steps.OrderBy(s => s.Order))
        {
            try
            {
                Task.Run(() => step.Run().AsTask()).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // the next step still has to run
            }
        }

        _container.Dispose();
    }

    /// <summary>
    /// The capture engine.
    /// </summary>
    public SnifferEngine Engine { get; }

    /// <summary>
    /// The bound MCP port (0 before <see cref="StartAsync"/> or with MCP disabled).
    /// </summary>
    public int Port => _stopped ? 0 : _container.Resolve<ListenerState>().Port; // the container is gone after the stop

    /// <summary>
    /// What the UI works with (valid after <see cref="StartAsync"/>).
    /// </summary>
    public StudioContext Context => _started ? _container.Resolve<StudioContext>() : throw new InvalidOperationException("the application is not started");

    /// <summary>
    /// The container (tests inspect the registrations and the shared instances).
    /// </summary>
    internal IContainer Container => _container;

    /// <summary>
    /// Raised after every MCP tool call.
    /// </summary>
    public event Action<ToolCallRecord>? ToolCalled
    {
        add { if (_dispatcher is not null) { _dispatcher.ToolCalled += value; } }
        remove { if (_dispatcher is not null) { _dispatcher.ToolCalled -= value; } }
    }

    /// <summary>
    /// Service provider for the desktop window's BlazorWebView: a scope of the same container (so the pages get the
    /// same engine and activity feed as the browser) with the framework services from <paramref name="configure"/>.
    /// The window needs no login and may open files in the file manager. The scope ends with the application.
    /// </summary>
    /// <param name="configure">Adds the WebView services.</param>
    public IServiceProvider CreateDesktopServices(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        services.AddLocalization(); // IStringLocalizer<Strings> of the shared UI
        configure(services);
        var scope = BeginDesktopScope(b => b.Populate(services));
        return new AutofacServiceProvider(scope);
    }

    /// <summary>
    /// For window hosts that own their service collection (Photino.Blazor builds its own provider): adds the services the
    /// UI injects, taken from one desktop scope of the application container, to <paramref name="services"/>. The
    /// <see cref="StudioContext"/> is the desktop one (no login, file manager, clipboard), the per-window edit state of
    /// the Settings page is one instance, exactly like in the scope of <see cref="CreateDesktopServices"/>. The scope ends with the application.
    /// </summary>
    /// <param name="services">The collection of the window host.</param>
    public void AddDesktopServices(IServiceCollection services)
    {
        services.AddLocalization(); // IStringLocalizer<Strings> of the shared UI
        var scope = BeginDesktopScope(_ => { });
        services.AddSingleton(_ => scope.Resolve<StudioContext>());
        services.AddSingleton(_ => scope.Resolve<SettingsDraft>());
        services.AddSingleton(_ => scope.Resolve<SettingsViewState>());
    }

    // The scope of the one desktop window: the browser's context with the desktop capabilities, plus what the caller registers.
    private ILifetimeScope BeginDesktopScope(Action<ContainerBuilder> register)
    {
        var browserContext = Context;
        var scope = _container.BeginLifetimeScope(b =>
        {
            register(b);
            b.Register(c => browserContext with
            {
                Info = browserContext.Info with { AuthRequired = false }, Files = _container.ResolveOptional<IFileActions>(),
                Clipboard = _container.ResolveOptional<IClipboardService>(), Desktop = true,
            })
                .AsSelf().SingleInstance();
        });
        _desktopScopes.Add(scope);
        return scope;
    }

    /// <summary>
    /// Login links for a browser: one new one-time code, one URL per address the listener can be reached by. Empty when
    /// no login is needed (no token, web UI off, login switched off). The caller shows them to the operator; they are secrets and must not be logged.
    /// </summary>
    /// <param name="ttl">How long the code stays valid.</param>
    public IReadOnlyList<string> CreateLoginLinks(TimeSpan ttl)
    {
        var port = Port;
        if (!_settings.Web.Enabled || _settings.McpToken is null || port == 0)
        {
            return [];
        }

        if (!_settings.Web.RequireLogin)
        {
            return []; // the login is off: PlainUrls are the way in
        }

        var code = _container.Resolve<TokenService>().CreateLoginCode(ttl);
        return LoginLinks.Hosts(_settings.Mcp.Host, LoginLinks.LocalAddresses(), Environment.MachineName).Select(h => $"http://{h}:{port}/login?code={code}").ToList();
    }

    /// <summary>
    /// The plain web UI addresses, one per address the listener can be reached by. Empty when the web UI is off or the
    /// login is switched on (<see cref="CreateLoginLinks"/> applies then). No secret in them.
    /// </summary>
    public IReadOnlyList<string> PlainUrls()
    {
        var port = Port;
        if (!_settings.Web.Enabled || _settings.Web.RequireLogin || port == 0)
        {
            return [];
        }

        return LoginLinks.Hosts(_settings.Mcp.Host, LoginLinks.LocalAddresses(), Environment.MachineName).Select(h => $"http://{h}:{port}/").ToList();
    }

    /// <summary>
    /// Starts everything; the dongle may be absent (it is connected as soon as it shows up).
    /// </summary>
    /// <exception cref="BindException">The MCP port is taken.</exception>
    public async Task StartAsync(CancellationToken ct = default)
    {
        _log.LogInformation("ble-sniffer-studio {Version} starting", StudioInfo.Version);
        UiLanguage.Apply(_settings.Ui.Language); // the windows (and server side code) use the language of the setting from the first page on
        _dispatcher?.ToolCalled += _activity.AddCall;
        var web = _container.ResolveOptional<WebServer>();
        if (web is not null)
        {
            await web.StartAsync(ct); // binds first: a taken port must not touch the dongle
        }

        _started = true; // the UI context needs the bound port
        Engine.Open();
        // desired state: applied when the dongle is (or becomes) available
        await Engine.StartupAsync(ct);
        await _container.Resolve<MqttHost>().StartAsync(); // builds, subscribes and starts the publisher when MQTT is on
        _container.Resolve<FirmwareService>().CheckAtStart(); // only when the user opted in; it never flashes
        if (web is not null)
        {
            _log.LogInformation("MCP endpoint: http://{Host}:{Port}/mcp", _settings.Mcp.Host, Port);
        }
    }

    /// <summary>
    /// Orderly shutdown: the <see cref="ShutdownStep"/>s of the modules run in their documented order (web server, MQTT
    /// which publishes offline, engine which stops the dongle), then the container is disposed. Every step runs
    /// exactly once even if an earlier one failed (the failure is logged): the dongle must always get its
    /// <c>stop</c> and be released. The components behind the steps are externally owned, so the container never
    /// disposes them a second time.
    /// </summary>
    public async Task StopAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        IReadOnlyList<ShutdownStep> steps = [];
        try
        {
            steps = _container.Resolve<IEnumerable<ShutdownStep>>().OrderBy(s => s.Order).ToList();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogError(ex, "the shutdown steps cannot be created");
        }

        foreach (var step in steps)
        {
            await Step(step.Name, () => step.Run().AsTask()).ConfigureAwait(false);
        }

        _log.LogInformation("stopped");
        foreach (var scope in _desktopScopes)
        {
            await Step("desktop services", () => scope.DisposeAsync().AsTask()).ConfigureAwait(false);
        }

        await Step("container", () => _container.DisposeAsync().AsTask()).ConfigureAwait(false); // the logger factory goes last
    }

    /// <summary>
    /// <see cref="StopAsync"/> for callers that must block, e.g. the exit handler of a UI thread: it runs on the thread
    /// pool, so no continuation needs the (blocked) calling thread's synchronisation context.
    /// </summary>
    public void StopBlocking() => Task.Run(StopAsync).GetAwaiter().GetResult();

    // Runs one shutdown step; a failure is logged and does not stop the following steps.
    private async Task Step(string name, Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogError(ex, "shutdown of the {Step} failed", name);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await StopAsync();
}
