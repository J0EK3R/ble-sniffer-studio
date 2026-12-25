// Command line parsing of the headless executable (hand written: the flag set is small and fixed).

using BleSnifferStudio.Config;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.Cli;

/// <summary>
/// A command line the parser rejects (unknown flag, missing value, bad number).
/// </summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>
/// Parsed command line.
/// </summary>
public sealed class CliOptions
{
    /// <summary>
    /// Usage text printed for <c>-h</c> and after usage errors.
    /// </summary>
    public const string Usage = """
        ble-sniffer-studio: BLE / XN297L sniffer dongle, MCP server and MQTT publisher (headless).

        Options (override environment and config file):
          --config PATH        TOML config file
          --port NAME          serial port of the dongle (default: auto-detect)
          --list-ports         list serial ports (device, VID:PID, product, serial number) and exit
          --record-dir DIR     directory for recordings
          --mcp-host HOST      MCP bind address (default 127.0.0.1)
          --mcp-port PORT      MCP port (default 8780)
          --no-mcp             do not start the MCP server
          --no-auth            MCP without token (loopback only)
          --no-web             do not serve the web UI
          --require-login      ask for the access token in the web UI for this run (default: the web UI is open)
          --mqtt-host HOST     MQTT broker host (enables MQTT)
          --mqtt-port PORT     MQTT broker port
          --no-mqtt            disable MQTT
          --log-level LEVEL    DEBUG, INFO, WARNING or ERROR
          --simulate           use a simulated dongle (demo / tests, no hardware)
          --simulate-dongles N use N simulated dongles (1 to 8; implies --simulate, several = multi dongle demo)
          --init-token PATH    write a new random MCP token file (never overwrites) and exit
          --show-token         print the stored access token (created on first use) and exit
          --regenerate-token   replace the stored access token by a new one, print it and exit
                               (a running program keeps the old token until it is restarted)
          --version            print the version and exit
          -h, --help           show this help
        """;

    /// <summary>Config file path.</summary>
    public string? Config { get; private set; }

    /// <summary>Serial port.</summary>
    public string? Port { get; private set; }

    /// <summary>List ports and exit.</summary>
    public bool ListPorts { get; private set; }

    /// <summary>Record directory.</summary>
    public string? RecordDir { get; private set; }

    /// <summary>MCP bind address.</summary>
    public string? McpHost { get; private set; }

    /// <summary>MCP port.</summary>
    public int? McpPort { get; private set; }

    /// <summary>Disable MCP.</summary>
    public bool NoMcp { get; private set; }

    /// <summary>Disable token check.</summary>
    public bool NoAuth { get; private set; }

    /// <summary>Disable the web UI.</summary>
    public bool NoWeb { get; private set; }

    /// <summary>Force the web login on for this run.</summary>
    public bool RequireLogin { get; private set; }

    /// <summary>MQTT host.</summary>
    public string? MqttHost { get; private set; }

    /// <summary>MQTT port.</summary>
    public int? MqttPort { get; private set; }

    /// <summary>Disable MQTT.</summary>
    public bool NoMqtt { get; private set; }

    /// <summary>Log level.</summary>
    public string? LogLevel { get; private set; }

    /// <summary>Simulated dongle.</summary>
    public bool Simulate { get; private set; }

    /// <summary>Number of simulated dongles (1 = the classic simulation).</summary>
    public int SimulateDongles { get; private set; } = 1;

    /// <summary>Token file to create.</summary>
    public string? InitToken { get; private set; }

    /// <summary>Print the stored token.</summary>
    public bool ShowToken { get; private set; }

    /// <summary>Replace the stored token.</summary>
    public bool RegenerateToken { get; private set; }

    /// <summary>Print the version.</summary>
    public bool ShowVersion { get; private set; }

    /// <summary>Print the help.</summary>
    public bool ShowHelp { get; private set; }

    /// <summary>
    /// Parses the arguments; <c>--flag=value</c> and <c>--flag value</c> are both accepted.
    /// </summary>
    /// <exception cref="UsageException">Unknown flag, missing value or bad number.</exception>
    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        var o = new CliOptions();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string? inline = null;
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.IndexOf('=') is var eq and > 0)
            {
                (arg, inline) = (arg[..eq], arg[(eq + 1)..]);
            }

            string Value() => inline ?? (++i < args.Count ? args[i] : throw new UsageException($"{arg} needs a value"));
            switch (arg)
            {
                case "--config": o.Config = Value(); break;
                case "--port": o.Port = Value(); break;
                case "--record-dir": o.RecordDir = Value(); break;
                case "--mcp-host": o.McpHost = Value(); break;
                case "--mcp-port": o.McpPort = Number(arg, Value()); break;
                case "--mqtt-host": o.MqttHost = Value(); break;
                case "--mqtt-port": o.MqttPort = Number(arg, Value()); break;
                case "--log-level": o.LogLevel = Level(Value()); break;
                case "--init-token": o.InitToken = Value(); break;
                case "--list-ports": o.ListPorts = Flag(arg, inline); break;
                case "--no-mcp": o.NoMcp = Flag(arg, inline); break;
                case "--no-auth": o.NoAuth = Flag(arg, inline); break;
                case "--no-web": o.NoWeb = Flag(arg, inline); break;
                case "--require-login": o.RequireLogin = Flag(arg, inline); break;
                case "--no-mqtt": o.NoMqtt = Flag(arg, inline); break;
                case "--simulate": o.Simulate = Flag(arg, inline); break;
                case "--simulate-dongles": (o.Simulate, o.SimulateDongles) = (true, DongleCount(arg, Value())); break;
                case "--show-token": o.ShowToken = Flag(arg, inline); break;
                case "--regenerate-token": o.RegenerateToken = Flag(arg, inline); break;
                case "--version": o.ShowVersion = Flag(arg, inline); break;
                case "-h" or "--help": o.ShowHelp = true; break;
                default: throw new UsageException($"unknown argument: {arg}");
            }
        }

        return o;
    }

    /// <summary>
    /// Applies the flags to loaded settings (the command line wins over file and environment).
    /// </summary>
    public void Apply(Settings s)
    {
        s.Sniffer.Port = Port ?? s.Sniffer.Port;
        s.Sniffer.RecordDir = RecordDir ?? s.Sniffer.RecordDir;
        s.Mcp.Host = McpHost ?? s.Mcp.Host;
        s.Mcp.Port = McpPort ?? s.Mcp.Port;
        s.Mqtt.Host = MqttHost ?? s.Mqtt.Host;
        s.Mqtt.Port = MqttPort ?? s.Mqtt.Port;
        s.Log.Level = LogLevel ?? s.Log.Level;
        s.Mcp.Enabled &= !NoMcp;
        s.Mqtt.Enabled = (s.Mqtt.Enabled || MqttHost is not null) && !NoMqtt;
        s.Web.Enabled &= !NoWeb;
        if (RequireLogin)
        {
            s.Web.RequireLogin = true;
            s.RequireLoginForced = true; // the Settings page must not switch it off for this run
        }

        if (SimulateDongles >= 2 && s.Sniffer.Dongles.Count == 0)
        {
            // several simulated dongles need one [[sniffer.dongle]] entry each; they are found by their simulated serial numbers
            s.Sniffer.Dongles = [.. Enumerable.Range(0, SimulateDongles).Select(i => new DongleSettings
            {
                Id = "d" + (i + 1), Label = "Simulated dongle " + (i + 1), Serial = SimulatedDongleSet.SerialOf(i),
            })];
        }
    }

    private static int DongleCount(string name, string text) =>
        int.TryParse(text, out var n) && n is >= 1 and <= SettingsLoader.MaxDongles ? n : throw new UsageException($"{name}: '{text}' is not a number from 1 to {SettingsLoader.MaxDongles}");

    private static bool Flag(string name, string? inline) =>
        inline is null ? true : throw new UsageException($"{name} takes no value");

    private static int Number(string name, string text) =>
        int.TryParse(text, out var n) && n is >= 0 and <= 65535 ? n : throw new UsageException($"{name}: '{text}' is not a valid port number");

    private static string Level(string text) =>
        text.ToUpperInvariant() is "DEBUG" or "INFO" or "WARNING" or "ERROR" ? text.ToUpperInvariant()
            : throw new UsageException("--log-level must be DEBUG, INFO, WARNING or ERROR");
}
