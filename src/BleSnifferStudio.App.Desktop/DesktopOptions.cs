// Command line of the Linux and macOS desktop apps (the same flags as the Windows app).

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// What the command line asks for. Everything else comes from the config file and the environment, like in the CLI (docs/config.md).
/// </summary>
/// <param name="Simulate">Use a simulated dongle with demo traffic.</param>
/// <param name="ConfigPath">TOML config file, or null.</param>
/// <param name="Port">Serial port of the dongle, or null for the automatic selection.</param>
/// <param name="NoMcp">Do not start the MCP / web listener (the window still works).</param>
/// <param name="StartupLogPath">File for the startup milestones of an unattended run, or null.</param>
public sealed record DesktopOptions(bool Simulate, string? ConfigPath, string? Port, bool NoMcp, string? StartupLogPath)
{
    /// <summary>
    /// Reads the flags: --simulate, --config PATH, --port NAME, --no-mcp, --startup-log PATH. Unknown arguments are ignored (the Windows app does the
    /// same, and a desktop launcher may add its own); a flag without a value counts as absent.
    /// </summary>
    /// <param name="args">The command line without the program name.</param>
    public static DesktopOptions Parse(IReadOnlyList<string> args) =>
        new(args.Contains("--simulate"), ValueOf(args, "--config"), ValueOf(args, "--port"), args.Contains("--no-mcp"), ValueOf(args, "--startup-log"));

    // The argument after the flag, or null.
    private static string? ValueOf(IReadOnlyList<string> args, string name)
    {
        for (var i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == name)
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
