// Application start: settings, token, single instance, host start and shutdown of the desktop shell.
//
// Command line: --simulate (simulated dongle), --config PATH, --port NAME, --no-mcp, --startup-log PATH (unattended
// runs, see StartupLog: no error dialog, progress and errors go to the file, exit code 2 on a startup error). Everything else comes from the
// same config file and environment variables as the CLI (see docs/config.md).

using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BleSnifferStudio.Config;
using BleSnifferStudio.Host;
using BleSnifferStudio.Simulation;
using Microsoft.Web.WebView2.Core;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// The WPF application object.
/// </summary>
public partial class App : Application
{
    private Mutex? _single;
    private StudioApp? _studio;
    private SimulatedTraffic? _traffic;
    private StartupLog _log = StartupLog.None;

    /// <inheritdoc />
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _log = StartupLog.FromArgs(e.Args);
        _log.Write("startup");
        _single = new Mutex(true, @"Local\ble-sniffer-studio", out var first);
        if (!first)
        {
            MessageBox.Show("ble-sniffer-studio is already running.", "ble-sniffer-studio", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1);
            return;
        }

        // errors raised later on the UI thread (e.g. the WebView failing to initialise) get the same dialog
        DispatcherUnhandledException += OnUnhandledError;
        try
        {
            RequireWebView2();
            await StartAsync(e.Args);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // any startup problem (bad config, taken port, unwritable file, missing runtime) is shown, never a crash dialog
            ShowErrorAndExit(ex.Message);
        }
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        // blocking the UI thread on the shutdown would deadlock: both run on the thread pool
        _studio?.StopBlocking();
        if (_traffic is not null)
        {
            Task.Run(() => _traffic.DisposeAsync().AsTask()).GetAwaiter().GetResult();
        }

        _single?.Dispose();
        base.OnExit(e);
    }

    // The window needs the Microsoft Edge WebView2 runtime; without it the user gets an instruction instead of a crash.
    private static void RequireWebView2()
    {
        string? version = null;
        try
        {
            version = CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            // handled below like an empty version
        }

        if (string.IsNullOrEmpty(version))
        {
            throw new InvalidOperationException("The Microsoft Edge WebView2 runtime is not installed. Install the Evergreen runtime " +
                                                "from https://developer.microsoft.com/microsoft-edge/webview2/ and start ble-sniffer-studio again.");
        }
    }

    private void OnUnhandledError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ShowErrorAndExit(e.Exception.Message);
    }

    private void ShowErrorAndExit(string message)
    {
        _log.Write("error: " + message);
        // an unattended run (--startup-log) must not block on a dialog nobody can click
        if (!_log.Enabled)
        {
            MessageBox.Show(message, "ble-sniffer-studio", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        Shutdown(2);
    }

    private async Task StartAsync(string[] args)
    {
        var simulate = args.Contains("--simulate");
        var configPath = ValueOf(args, "--config");
        var env = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(d => (string)d.Key, d => (string?)d.Value ?? "");
        // the generated token file is only a fallback: the environment and [mcp] token_file win
        var settings = SettingsLoader.Load(configPath, env, s =>
        {
            s.Sniffer.Port = ValueOf(args, "--port") ?? s.Sniffer.Port;
            s.Mcp.Enabled &= !args.Contains("--no-mcp");
        }, defaultToken: EnsureToken);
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
        var context = _studio.Context with { Info = _studio.Context.Info with { AuthRequired = false }, Files = new ExplorerFileActions() };
        MainWindow = new MainWindow(context, _log);
        MainWindow.Show();
        _log.Write("window-shown");
    }

    // Fallback token of the MCP endpoint: a file in the user profile that is created on first start.
    private static string EnsureToken()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ble-sniffer-studio", "mcp-token.txt");
        if (File.Exists(path))
        {
            return File.ReadAllText(path).Trim();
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
