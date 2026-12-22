// Composition root of the headless application: engine, MCP (HTTP) server and, later, MQTT with their lifecycle.
//
// Kept apart from the command line so tests can build the whole application with a simulated dongle and a
// listener on a free port.

using System.Net;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.Mcp;
using BleSnifferStudio.Mqtt;
using Microsoft.AspNetCore.Builder;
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
    private WebApplication? _web;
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
        _logs = CreateLogging(settings, options.ConsoleLog);
        _log = _logs.CreateLogger("studio");
        var ports = options.PortEnumerator ?? new SystemPortEnumerator();
        var engineOptions = new EngineOptions
        {
            BufferFrames = settings.Sniffer.BufferFrames, RecordDir = settings.Sniffer.RecordDir,
            RetryInitial = options.RetryInitial ?? TimeSpan.FromSeconds(2), RetryMax = options.RetryMax ?? TimeSpan.FromSeconds(10),
        };
        Engine = new SnifferEngine(options.Opener ?? new SerialPortOpener(),
            () => PortSelection.Select(ports.List(), settings.Sniffer.Port, settings.Sniffer.UsbIds), engineOptions, null, _logs.CreateLogger("engine"));
        if (settings.Mqtt.Enabled)
        {
            _mqtt = new MqttPublisher(settings.Mqtt, Engine.Status, options.MqttConnections ?? new MqttNetConnectionFactory(settings.Mqtt),
                null, null, _logs.CreateLogger("mqtt"));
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
        if (_dispatcher is not null)
        {
            await StartHttpAsync(_dispatcher, ct); // binds first: a taken port must not touch the dongle
        }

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
    /// Orderly shutdown: MCP, MQTT (publishes offline), then the dongle (stops capture).
    /// </summary>
    public async Task StopAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        if (_web is not null)
        {
            await _web.StopAsync();
            await _web.DisposeAsync();
        }

        if (_mqtt is not null)
        {
            await _mqtt.DisposeAsync(); // publishes offline
        }

        await Engine.DisposeAsync();
        _log.LogInformation("stopped");
        _logs.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await StopAsync();

    // Builds and starts the Kestrel listener serving /healthz and /mcp.
    private async Task StartHttpAsync(McpDispatcher dispatcher, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_logs);
        builder.Services.AddSingleton<ILoggerFactory>(_logs);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = null; // the handler enforces its own 256 KiB limit and answers 413
            k.Listen(ResolveHost(_settings.Mcp.Host), _settings.Mcp.Port);
        });
        var app = builder.Build();
        var http = new McpHttp(dispatcher, _settings.NoAuth ? null : _settings.McpToken);
        app.Run(http.HandleAsync);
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
    }

    // Host name or address of the setting as an IP address.
    private static IPAddress ResolveHost(string host) =>
        IPAddress.TryParse(host, out var ip) ? ip : host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? IPAddress.Loopback : Dns.GetHostAddresses(host).First();

    // Console (stderr) plus optional rotating file, filtered by the configured level.
    private static ILoggerFactory CreateLogging(Settings settings, bool console)
    {
        var level = settings.Log.Level.ToUpperInvariant() switch
        {
            "DEBUG" => LogLevel.Debug, "WARNING" => LogLevel.Warning, "ERROR" => LogLevel.Error, _ => LogLevel.Information,
        };
        return LoggerFactory.Create(b =>
        {
            b.SetMinimumLevel(level);
            b.AddFilter("Microsoft", LogLevel.Warning); // Kestrel chatter only on problems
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
