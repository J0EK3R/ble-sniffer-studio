// Bridge from the file actions (created with the container, before the window exists) to the dialogs of the window.

using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;
using Photino.NET;

namespace BleSnifferStudio.App.Desktop.Unix;

/// <summary>
/// Shows the native open / folder / save dialogs of the window once <see cref="Attach"/> has been called. The dialogs run on the UI thread of the window.
/// Before the window exists (or without one) every dialog answers "nothing chosen".
/// </summary>
public sealed class WindowDialogs
{
    private PhotinoWindow? _window;

    /// <summary>
    /// Connects the dialogs to the window.
    /// </summary>
    /// <param name="window">The one window of the app.</param>
    public void Attach(PhotinoWindow window) => _window = window;

    /// <summary>
    /// Asks the operator for a file, folder or file to create.
    /// </summary>
    /// <param name="kind">What to choose.</param>
    /// <param name="folder">The folder the dialog starts in, or null.</param>
    /// <returns>The chosen path, or null when cancelled or when there is no window.</returns>
    public Task<string?> ChooseAsync(PathChoice kind, string? folder)
    {
        var window = _window;
        if (window is null)
        {
            return Task.FromResult<string?>(null);
        }

        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // GTK and Cocoa dialogs belong to the thread of the window loop
        window.Invoke(() =>
        {
            try
            {
                done.SetResult(Show(window, kind, folder ?? ""));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                done.SetException(ex);
            }
        });
        return done.Task;
    }

    // The dialog call; null when cancelled.
    private static string? Show(PhotinoWindow window, PathChoice kind, string folder) => kind switch
    {
        PathChoice.Folder => window.ShowOpenFolder("Choose a folder", folder, false)?.FirstOrDefault(),
        PathChoice.SaveFile => window.ShowSaveFile("Choose a file", folder, null),
        _ => window.ShowOpenFile("Choose a file", folder, false, null)?.FirstOrDefault(),
    };
}
