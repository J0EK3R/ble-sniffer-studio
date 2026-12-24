// Run of the Linux and macOS desktop apps: settings, single instance, host start, window (or the fallback) and orderly shutdown.
//
// Command line: --simulate (simulated dongle), --config PATH, --port NAME, --no-mcp, --startup-log PATH (unattended runs, see StartupLog:
// progress and errors go to the file, exit code 2 on a startup error). Everything else comes from the same config file and environment variables as the CLI
// (docs/config.md). Exit codes: 0 normal end, 1 already running, 2 startup error, 3 no window possible and no browser fallback.

using System.Collections;
using System.Runtime.InteropServices;
using BleSnifferStudio.App.Desktop.Unix;
using BleSnifferStudio.Config;
using BleSnifferStudio.Host;
using BleSnifferStudio.Host.Composition;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// The shared main of the two start projects. The platform contributes its command lines; everything else is the same.
/// </summary>
public static class DesktopApp
{
    /// <summary>
    /// Runs the app on the calling (main) thread and returns the exit code.
    /// </summary>
    /// <param name="args">Command line.</param>
    /// <param name="commands">The command lines of this operating system.</param>
    public static int Run(string[] args, IPlatformCommands commands)
    {
        var options = DesktopOptions.Parse(args);
        var log = StartupLog.At(options.StartupLogPath);
        log.Write("startup");
        var env = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "");
        try
        {
            using var instance = SingleInstance.TryAcquire(StudioPaths.DataDir(env));
            if (instance is null)
            {
                Console.Error.WriteLine("ble-sniffer-studio is already running.");
                log.Write("error: already running");
                return 1;
            }

            return RunCore(options, env, commands, log);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // any startup problem (bad config, taken port, unwritable file) is a message, never a crash dump
            log.Write("error: " + ex.Message);
            Console.Error.WriteLine("ble-sniffer-studio: " + ex.Message);
            return 2;
        }
    }

    private static int RunCore(DesktopOptions options, Dictionary<string, string> env, IPlatformCommands commands, StartupLog log)
    {
        // the generated token file is only a fallback: the environment and [mcp] token_file win
        var settings = SettingsLoader.Load(options.ConfigPath, env, s =>
        {
            s.Sniffer.Port = options.Port ?? s.Sniffer.Port;
            s.Mcp.Enabled &= !options.NoMcp;
        }, tokenStore: new TokenStore(StudioPaths.DataDir(env)));
        var dongle = options.Simulate ? new SimulatedDongle() : null;
        var runner = new ProcessRunner();
        var dialogs = new WindowDialogs();
        IReadOnlyList<Autofac.Module> modules = dongle is null
            ? [new DesktopPlatformModule(commands, runner, dialogs)]
            : [new DesktopPlatformModule(commands, runner, dialogs), new SimulationModule(dongle)];
        using var stop = new CancellationTokenSource();
        // SIGTERM (service managers, kill) and Ctrl+C take the same orderly path as closing the window
        using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; stop.Cancel(); });
        using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; stop.Cancel(); });

        var studio = new StudioApp(settings, new StudioOptions { ConfigPath = options.ConfigPath ?? SettingsLoader.DefaultConfigPath(env) ?? StudioPaths.ConfigFile(env), Modules = modules });
        SimulatedTraffic? traffic = null;
        try
        {
            studio.StartAsync().GetAwaiter().GetResult();
            if (dongle is not null)
            {
                traffic = new SimulatedTraffic(dongle);
                traffic.Start();
            }

            return ShowWindow(studio, commands, runner, dialogs, log, stop.Token);
        }
        finally
        {
            // the shutdown runs on the thread pool: the main thread may still be owned by the window loop
            studio.StopBlocking();
            if (traffic is not null)
            {
                Task.Run(() => traffic.DisposeAsync().AsTask()).GetAwaiter().GetResult();
            }
        }
    }

    // The window; when it cannot be created the fallback (see WindowFallback).
    private static int ShowWindow(StudioApp studio, IPlatformCommands commands, IProcessRunner runner, WindowDialogs dialogs, StartupLog log, CancellationToken stop)
    {
        if (!commands.HasDisplay)
        {
            return WindowFallback.Run(studio, commands, runner, log, stop, "no graphical session found (DISPLAY and WAYLAND_DISPLAY are empty)");
        }

        try
        {
            PhotinoWindowHost.Run(studio, dialogs, log, stop);
            return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // a missing native library (WebKitGTK), a failing GTK start or a broken web view: never a crash dump
            return WindowFallback.Run(studio, commands, runner, log, stop, "the window could not be created: " + Describe(ex));
        }
    }

    // One line of the innermost message: DI and the type loader wrap the interesting one. The loader text lists every place it looked in, so the line
    // that names the missing library ("libwebkit2gtk-4.1.so.0: cannot open shared object file") is preferred over the first one.
    internal static string Describe(Exception ex)
    {
        while (ex.InnerException is not null)
        {
            ex = ex.InnerException;
        }

        var lines = ex.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = lines.FirstOrDefault(l => l.Contains("cannot open shared object", StringComparison.Ordinal)) ?? lines.FirstOrDefault() ?? ex.GetType().Name;
        return line.TrimEnd(':', ' ');
    }
}
