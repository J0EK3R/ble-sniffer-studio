// Optional progress / error log for unattended starts (CI smoke test): `--startup-log PATH`.

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// Appends one line per startup milestone (startup, window-shown, webview-initialized, ui-rendered) or error to a file. When enabled the
/// app shows no error dialog and exits with code 2 on a startup error. Without a path every call is a no-op. Same format as the Windows app.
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
    /// True when a path was given.
    /// </summary>
    public bool Enabled => _path is not null;

    /// <summary>
    /// A log that appends to <paramref name="path"/>; null gives <see cref="None"/>.
    /// </summary>
    /// <param name="path">The log file (made absolute).</param>
    public static StartupLog At(string? path) => path is null ? None : new StartupLog(Path.GetFullPath(path));

    /// <summary>
    /// Appends a line; may be called from any thread. A failing log never breaks the app.
    /// </summary>
    /// <param name="line">The milestone or error text.</param>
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the log is a diagnostic aid only
        }
    }
}
