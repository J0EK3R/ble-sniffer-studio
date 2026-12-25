// Runs the headless application: command line -> settings -> StudioApp, until the stop token is cancelled.
//
// Exit codes: 0 normal end, 2 configuration or usage error, 3 the MCP port cannot be bound.

using System.Security.Cryptography;
using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Host;
using BleSnifferStudio.Host.Composition;
using BleSnifferStudio.Link;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.Cli;

/// <summary>
/// Testable entry point of the executable.
/// </summary>
public static class CliRunner
{
    /// <summary>Exit code for configuration and usage errors.</summary>
    public const int ExitConfig = 2;

    /// <summary>Exit code when the MCP port cannot be bound.</summary>
    public const int ExitBind = 3;

    /// <summary>
    /// Executes the command line.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <param name="env">Environment variables.</param>
    /// <param name="stdout">Normal output.</param>
    /// <param name="stderr">Error output and logs.</param>
    /// <param name="stop">Cancelled on Ctrl+C / SIGTERM (or by a test).</param>
    /// <param name="started">Called with the running application (tests learn the bound port here).</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(string[] args, IReadOnlyDictionary<string, string> env, TextWriter stdout, TextWriter stderr,
        CancellationToken stop, Action<StudioApp>? started = null)
    {
        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (UsageException ex)
        {
            await stderr.WriteLineAsync($"error: {ex.Message}\n\n{CliOptions.Usage}");
            return ExitConfig;
        }

        if (options.ShowHelp)
        {
            await stdout.WriteLineAsync(CliOptions.Usage);
            return 0;
        }

        if (options.ShowVersion)
        {
            await stdout.WriteLineAsync($"{StudioInfo.Name} {StudioInfo.Version}");
            return 0;
        }

        if (options.ListPorts)
        {
            await stdout.WriteLineAsync(PortSelection.Describe(new SystemPortEnumerator().List()));
            return 0;
        }

        if (options.InitToken is not null)
        {
            return await InitTokenAsync(options.InitToken, stdout, stderr);
        }

        if (options.ShowToken || options.RegenerateToken)
        {
            var store = new TokenStore(StudioPaths.DataDir(env));
            await stdout.WriteLineAsync(options.RegenerateToken ? store.Regenerate() : store.GetOrCreate());
            return 0;
        }

        Settings settings;
        try
        {
            settings = SettingsLoader.Load(options.Config, env, options.Apply, options.NoAuth, tokenStore: new TokenStore(StudioPaths.DataDir(env)));
        }
        catch (Exception ex) when (ex is ConfigFileException or ConfigException)
        {
            await stderr.WriteLineAsync($"configuration error: {ex.Message}");
            return ExitConfig;
        }

        return await RunAppAsync(settings, options, options.Config ?? SettingsLoader.DefaultConfigPath(env) ?? StudioPaths.ConfigFile(env), stderr, stop, started);
    }

    // Starts the application and waits for the stop request.
    private static async Task<int> RunAppAsync(Settings settings, CliOptions options, string? configPath, TextWriter stderr, CancellationToken stop, Action<StudioApp>? started)
    {
        var simulated = options.Simulate ? SimulatedSetup.Create(settings, options.SimulateDongles) : null;
        var studioOptions = new StudioOptions { ConfigPath = configPath, Modules = CliModules(simulated?.Module) };
        await using var traffic = simulated;
        var app = new StudioApp(settings, studioOptions);
        try
        {
            await app.StartAsync(stop);
            traffic?.Start();
            await PrintLoginLinksAsync(app, stderr);
            started?.Invoke(app);
            await Task.Delay(Timeout.Infinite, stop);
        }
        catch (OperationCanceledException)
        {
            // normal end: Ctrl+C / SIGTERM
        }
        catch (BindException ex)
        {
            await app.StopAsync();
            await stderr.WriteLineAsync($"error: {ex.Message}");
            return ExitBind;
        }
        catch (ConfigException ex)
        {
            await app.StopAsync();
            await stderr.WriteLineAsync($"configuration error: {ex.Message}");
            return ExitConfig;
        }

        await app.StopAsync();
        return 0;
    }

    // Tells the operator how to get into the web UI. Login links are one-time secrets: they go straight to the error
    // stream and never through the logger (log file, activity feed).
    private static async Task PrintLoginLinksAsync(StudioApp app, TextWriter stderr)
    {
        foreach (var link in app.CreateLoginLinks(TimeSpan.FromMinutes(60)))
        {
            await stderr.WriteLineAsync($"Open this link once to log in (valid 60 minutes): {link}");
        }

        // login switched off: the plain addresses are all there is to say (no secret in them)
        foreach (var url in app.PlainUrls())
        {
            await stderr.WriteLineAsync($"Web UI (no login): {url}");
        }
    }

    // Platform modules of the CLI: log lines also go to stderr; --simulate swaps the real dongle for the simulated one.
    private static IReadOnlyList<Module> CliModules(SimulationModule? simulation) =>
        simulation is null ? [new CliModule()] : [new CliModule(), simulation];

    // Creates a random token file for [mcp] token_file; refuses to overwrite an existing file.
    private static async Task<int> InitTokenAsync(string path, TextWriter stdout, TextWriter stderr)
    {
        if (File.Exists(path))
        {
            await stderr.WriteLineAsync($"error: {path} already exists, not overwriting");
            return ExitConfig;
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, token + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(full, UnixFileMode.UserRead | UnixFileMode.UserWrite); // the token is a secret
        }

        await stdout.WriteLineAsync($"token written to {full}; set [mcp] token_file = \"{path}\" or BLE_SNIFFER_MCP_TOKEN");
        return 0;
    }
}
