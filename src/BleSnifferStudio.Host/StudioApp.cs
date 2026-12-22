// Composition root of the headless application: engine, MCP (HTTP) server and, later, MQTT with their lifecycle.
//
// Kept apart from the command line so tests can build the whole application with a simulated dongle and a
// listener on a free port.

using System.Net;
using BleSnifferStudio.Config;
using BleSnifferStudio.Dissectors;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.Mcp;
using BleSnifferStudio.Mqtt;
using BleSnifferStudio.UI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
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
    /// Opens the serial port; default: the real one.
    /// </summary>
    public ISerialOpener? Opener { get; init; }

    /// <summary>
    /// Lists serial ports for auto-detection; default: the system ports.
    /// </summary>
    public IPortEnumerator? PortEnumerator { get; init; }

    /// <summary>
    /// Console logging (the CLI wants it, tests do not).
    /// </summary>
    public bool ConsoleLog { get; init; }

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
}

/// <summary>
/// The running application.
/// </summary>
public sealed class StudioApp : IAsyncDisposable
{
    private readonly Settings _settings;
    private readonly ILoggerFactory _logs;
    private readonly ILogger _log;
    private readonly McpDispatcher? _dispatcher;
    private readonly MqttPublisher? _mqtt;
    private readonly ActivityLog _activity = new();
    private readonly StudioOptions _options;
    private WebApplication? _web;
    private StudioContext? _context;
    private bool _stopped;

    /// <summary>
    /// Builds the components (nothing runs yet).
    /// </summary>
    /// <param name="settings">Effective settings.</param>
    /// <param name="options">Replaceable parts.</param>
    public StudioApp(Settings settings, StudioOptions? options = null)
    {
        options ??= new StudioOptions();
        _settings = settings;
        _options = options;
        _logs = CreateLogging(settings, options.ConsoleLog, _activity);
        _log = _logs.CreateLogger("studio");
        var ports = options.PortEnumerator ?? new SystemPortEnumerator();
        var engineOptions = new EngineOptions
        {
            BufferFrames = settings.Sniffer.BufferFrames, RecordDir = settings.Sniffer.RecordDir, Dissect = settings.Dissect.Enabled,
            RetryInitial = options.RetryInitial ?? TimeSpan.FromSeconds(2), RetryMax = options.RetryMax ?? TimeSpan.FromSeconds(10),
            DissectorModules = [new DissectorsModule()], // vendor protocols that live in advertising data
        };
        Engine = new SnifferEngine(options.Opener ?? new SerialPortOpener(),
            () => PortSelection.Select(ports.List(), settings.Sniffer.Port, settings.Sniffer.UsbIds), engineOptions, null, _logs.CreateLogger("engine"));
        if (settings.Mqtt.Enabled)
        {
            _mqtt = new MqttPublisher(settings.Mqtt, Engine.Status, options.MqttConnections ?? new MqttNetConnectionFactory(settings.Mqtt),
                null, null, _logs.CreateLogger("mqtt"), settings.Dissect.MqttDecoded ? Engine.Dissection : null);
            Engine.Subscribe(_mqtt);
        }

        if (settings.Mcp.Enabled)
        {
            _dispatcher = new McpDispatcher(new ToolContext(Engine, new Limits(settings.Mcp.MaxResponseChars, settings.Mcp.MaxWaitS), _mqtt is null ? null : _mqtt.Status),
                _logs.CreateLogger("mcp"));
        }
    }

    /// <summary>
    /// The capture engine.
    /// </summary>
    public SnifferEngine Engine { get; }

    /// <summary>
    /// The bound MCP port (0 before <see cref="StartAsync"/> or with MCP disabled).
    /// </summary>
    public int Port { get; private set; }

    /// <summary>
    /// What the UI works with (valid after <see cref="StartAsync"/>); the desktop shell hands it to its WebView.
    /// </summary>
    public StudioContext Context => _context ?? throw new InvalidOperationException("the application is not started");

    /// <summary>
    /// Raised after every MCP tool call.
    /// </summary>
    public event Action<ToolCallRecord>? ToolCalled
    {
        add { if (_dispatcher is not null) { _dispatcher.ToolCalled += value; } }
        remove { if (_dispatcher is not null) { _dispatcher.ToolCalled -= value; } }
    }

    /// <summary>
    /// Starts everything; the dongle may be absent (it is connected as soon as it shows up).
    /// </summary>
    /// <exception cref="BindException">The MCP port is taken.</exception>
    public async Task StartAsync(CancellationToken ct = default)
    {
        _log.LogInformation("ble-sniffer-studio {Version} starting", StudioInfo.Version);
        _dispatcher?.ToolCalled += _activity.AddCall;
        if (_dispatcher is not null)
        {
            await StartHttpAsync(_dispatcher, ct); // binds first: a taken port must not touch the dongle
        }

        _context ??= CreateContext(false); // no listener (MCP off): a desktop shell still shows the UI in-process
        Engine.Open();
        // desired state: applied when the dongle is (or becomes) available
        await Engine.ConfigureAsync(_settings.Sniffer.Initial, _settings.Sniffer.Autostart, ct);
        _mqtt?.Start();
        if (_web is not null)
        {
            _log.LogInformation("MCP endpoint: http://{Host}:{Port}/mcp", _settings.Mcp.Host, Port);
        }
    }

    /// <summary>
    /// Orderly shutdown: MCP, MQTT (publishes offline), then the dongle (stops capture). Every step runs even if an
    /// earlier one failed (the failure is logged): the dongle must always get its <c>stop</c> and be released.
    /// </summary>
    public async Task StopAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        if (_web is { } web)
        {
            await Step("web server", async () =>
            {
                await web.StopAsync().ConfigureAwait(false);
                await web.DisposeAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        if (_mqtt is { } mqtt)
        {
            await Step("MQTT", async () => await mqtt.DisposeAsync().ConfigureAwait(false)).ConfigureAwait(false); // publishes offline
        }

        await Step("engine", async () => await Engine.DisposeAsync().ConfigureAwait(false)).ConfigureAwait(false);
        _log.LogInformation("stopped");
        _logs.Dispose();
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

    // Builds and starts the Kestrel listener serving /healthz, /mcp and (optionally) the web UI.
    private async Task StartHttpAsync(McpDispatcher dispatcher, CancellationToken ct)
    {
        // content root = the program directory (not the working directory), so wwwroot of a published app is found
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILoggerFactory>(_logs);
        var web = _settings.Web.Enabled;
        if (web)
        {
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider(); // no key files on disk
            builder.Services.AddRazorComponents().AddInteractiveServerComponents();
            builder.WebHost.UseStaticWebAssets(); // framework scripts (_framework/blazor.web.js) from the build manifest
            builder.Services.AddSingleton(_ => Context); // resolved when the first circuit starts, after the bind
        }

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = null; // the handler enforces its own 256 KiB limit and answers 413
            k.Listen(ResolveHost(_settings.Mcp.Host), _settings.Mcp.Port);
        });
        var app = builder.Build();
        var token = _settings.NoAuth ? null : _settings.McpToken;
        var http = new McpHttp(dispatcher, token);
        var recordDir = Path.GetFullPath(_settings.Sniffer.RecordDir);
        var endpoints = new WebEndpoints(new WebAuth(token), recordDir);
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
            app.UseStaticFiles();
            app.UseAntiforgery();
            app.MapGet("/download/{**file}", (string file) => endpoints.Download(file));
            app.MapRazorComponents<UI.App>().AddInteractiveServerRenderMode();
        }

        try
        {
            await app.StartAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            await app.DisposeAsync();
            var text = $"cannot bind MCP port {_settings.Mcp.Host}:{_settings.Mcp.Port}: {ex.Message}";
            throw new BindException(text, ex);
        }

        _web = app;
        Port = new Uri(app.Urls.First().Replace("[::]", "localhost").Replace("0.0.0.0", "localhost")).Port;
        _context = CreateContext(web);
    }

    // The facts and services the UI gets.
    private StudioContext CreateContext(bool web)
    {
        var configPath = _options.ConfigPath ?? SettingsLoader.ConfigFileName;
        var host = _settings.Mcp.Host;
        var info = new StudioInfoView(_dispatcher is null ? null : $"http://{host}:{Port}/mcp", _settings.McpToken is not null && !_settings.NoAuth,
            _dispatcher is null ? "No listener (MCP is off)." : web ? $"Listening on {host}:{Port} (MCP and web UI)." : $"Listening on {host}:{Port} (MCP only).",
            Path.GetFullPath(_settings.Sniffer.RecordDir), File.Exists(configPath) ? Path.GetFullPath(configPath) : null);
        return new StudioContext(Engine, _activity, info, _mqtt is null ? null : _mqtt.Status, new ConfigFileSaver(configPath));
    }

    // Host name or address of the setting as an IP address.
    private static IPAddress ResolveHost(string host) =>
        IPAddress.TryParse(host, out var ip) ? ip : host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? IPAddress.Loopback : Dns.GetHostAddresses(host).First();

    // Console (stderr) plus optional rotating file, filtered by the configured level.
    private static ILoggerFactory CreateLogging(Settings settings, bool console, ActivityLog activity)
    {
        var level = settings.Log.Level.ToUpperInvariant() switch
        {
            "DEBUG" => LogLevel.Debug, "WARNING" => LogLevel.Warning, "ERROR" => LogLevel.Error, _ => LogLevel.Information,
        };
        return LoggerFactory.Create(b =>
        {
            b.SetMinimumLevel(level);
            b.AddFilter("Microsoft", LogLevel.Warning); // Kestrel chatter only on problems
            b.AddProvider(new ActivityLogProvider(activity));
            if (console)
            {
                b.AddSimpleConsole(o =>
                {
                    o.SingleLine = true;
                    o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
                });
                b.Services.Configure<Microsoft.Extensions.Logging.Console.ConsoleLoggerOptions>(o => o.LogToStandardErrorThreshold = LogLevel.Trace); // stdout stays free
            }

            if (!string.IsNullOrEmpty(settings.Log.File))
            {
                b.AddProvider(new FileLoggerProvider(settings.Log.File));
            }
        });
    }
}
