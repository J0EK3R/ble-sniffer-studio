// Application start: settings, token, single instance, host start and shutdown of the desktop shell.
//
// Command line: --simulate (simulated dongle), --config PATH, --port NAME, --no-mcp. Everything else comes from the
// same config file and environment variables as the CLI (see docs/config.md).

using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BleSnifferStudio.Config;
using BleSnifferStudio.Host;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// The WPF application object.
/// </summary>
public partial class App : Application
{
    private Mutex? _single;
    private StudioApp? _studio;
    private SimulatedTraffic? _traffic;

    /// <inheritdoc />
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _single = new Mutex(true, @"Local\ble-sniffer-studio", out var first);
        if (!first)
        {
            MessageBox.Show("ble-sniffer-studio is already running.", "ble-sniffer-studio", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1);
            return;
        }

        try
        {
            await StartAsync(e.Args);
        }
        catch (Exception ex) when (ex is ConfigFileException or BindException or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "ble-sniffer-studio", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(2);
        }
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        _studio?.StopAsync().GetAwaiter().GetResult();
        _traffic?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _single?.Dispose();
        base.OnExit(e);
    }

    private async Task StartAsync(string[] args)
    {
        var simulate = args.Contains("--simulate");
        var configPath = ValueOf(args, "--config");
        var env = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(d => (string)d.Key, d => (string?)d.Value ?? "");
        env.TryAdd(SettingsLoader.EnvMcpToken, EnsureToken(env));
        var settings = SettingsLoader.Load(configPath, env, s =>
        {
            s.Sniffer.Port = ValueOf(args, "--port") ?? s.Sniffer.Port;
            s.Mcp.Enabled &= !args.Contains("--no-mcp");
        });
        var dongle = simulate ? new SimulatedDongle() : null;
        _studio = new StudioApp(settings, new StudioOptions
        {
            Opener = dongle,
            PortEnumerator = simulate ? new SimulatedPorts() : new WindowsPortEnumerator(),
            ConfigPath = configPath ?? SettingsLoader.DefaultConfigPath(env),
        });
        await _studio.StartAsync();
        if (dongle is not null)
        {
            _traffic = new SimulatedTraffic(dongle);
            _traffic.Start();
        }

        // the window talks to the engine in-process: no login is needed there
        var context = _studio.Context with { Info = _studio.Context.Info with { AuthRequired = false } };
        MainWindow = new MainWindow(context);
        MainWindow.Show();
    }

    // Token of the MCP endpoint: environment, else a file in the user profile that is created on first start.
    private static string EnsureToken(IReadOnlyDictionary<string, string> env)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ble-sniffer-studio", "mcp-token.txt");
        if (File.Exists(path))
        {
            return File.ReadAllText(path).Trim();
        }

        if (env.ContainsKey(SettingsLoader.EnvMcpToken))
        {
            return env[SettingsLoader.EnvMcpToken];
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        File.WriteAllText(path, token + "\n"); // the profile directory is private to the user
        return token;
    }

    private static string? ValueOf(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // Port list of the simulation: one dongle that always matches.
    private sealed class SimulatedPorts : BleSnifferStudio.Link.IPortEnumerator
    {
        public IReadOnlyList<BleSnifferStudio.Link.PortInfo> List() => [new("SIM0", 0x2FE3, 0x0100, "XN297L Sniffer (simulated)")];
    }
}
