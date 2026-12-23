// Optional progress / error log for unattended starts (CI smoke test): `--startup-log PATH`.

using System.IO;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// Appends one line per startup milestone (startup, window-shown, webview-initialized, navigation-completed,
/// ui-rendered) or error to a file. When enabled the app also shows no error dialog (nobody can click it in CI) and
/// exits with code 2 on a startup error. Without the option every call is a no-op.
/// </summary>
public sealed class StartupLog
{
    private readonly string? _path;
    private readonly object _lock = new();

    private StartupLog(string? path) => _path = path;

    /// <summary>
    /// A log that discards everything.
    /// </summary>
    public static StartupLog None { get; } = new(null);

    /// <summary>
    /// True when --startup-log was given.
    /// </summary>
    public bool Enabled => _path is not null;

    /// <summary>
    /// Reads --startup-log PATH from the command line.
    /// </summary>
    public static StartupLog FromArgs(string[] args)
    {
        var i = Array.IndexOf(args, "--startup-log");
        return i >= 0 && i + 1 < args.Length ? new StartupLog(Path.GetFullPath(args[i + 1])) : None;
    }

    /// <summary>
    /// Appends a line; may be called from any thread. A failing log never breaks the app.
    /// </summary>
    public void Write(string line)
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            lock (_lock)
            {
                File.AppendAllText(_path, line + Environment.NewLine);
            }
        }
        catch (IOException)
        {
            // the log is a diagnostic aid only
        }
    }
}
