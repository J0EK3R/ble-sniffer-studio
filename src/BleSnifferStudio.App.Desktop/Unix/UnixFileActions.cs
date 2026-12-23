// Local file actions of the desktop window on Linux and macOS: show in the file manager, and the native file dialogs.
//
// Only this window can reach them (a browser session has no IFileActions). The path is checked by PathLocator first (same rules as
// Explorer on Windows: no quote, no URL), the file manager is started through the platform's command line, never through a shell.

using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;

namespace BleSnifferStudio.App.Desktop.Unix;

/// <summary>
/// Shows paths in the file manager and offers the choose dialogs of the window. A missing tool or window gives the fallback the UI already knows:
/// a message instead of the action, or "no choice" (the text field stays).
/// </summary>
public sealed class UnixFileActions(IPlatformCommands commands, IProcessRunner runner, WindowDialogs dialogs) : IFileActions
{
    // Longest wait for the file manager to report an error (it may keep running; that counts as started).
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(3);

    // 1 while a start is being prepared: a second click in that time is refused instead of starting a second window.
    private int _opening;

    /// <inheritdoc />
    public void ShowInFolder(string path) => _ = OpenLocationAsync(path);

    /// <inheritdoc />
    public async Task<FileActionResult> OpenLocationAsync(string path)
    {
        if (Interlocked.Exchange(ref _opening, 1) == 1)
        {
            return new FileActionResult(false, "The file manager is already being opened.");
        }

        try
        {
            // the file system is asked on a worker (a dead share must not freeze the window)
            var target = await PathLocator.LocateAsync(path, PathLocator.ProbeFileSystem, PathLocator.DefaultTimeout);
            if (!target.Ok)
            {
                return new FileActionResult(false, target.Message);
            }

            var call = commands.ShowLocation(target);
            var result = await runner.RunAsync(call, StartWait);
            return result.Succeeded
                ? new FileActionResult(true, "")
                : new FileActionResult(false, $"The file manager could not be opened ({call.File}: {(result.Error.Length > 0 ? result.Error : "failed")}).");
        }
        finally
        {
            Volatile.Write(ref _opening, 0);
        }
    }

    /// <inheritdoc />
    public async Task<string?> ChooseAsync(PathChoice kind, string? startPath)
    {
        var folder = await PathLocator.StartFolderAsync(startPath, PathLocator.ProbeFileSystem);
        return await dialogs.ChooseAsync(kind, folder);
    }
}
