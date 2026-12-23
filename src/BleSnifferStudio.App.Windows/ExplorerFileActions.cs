// Local file actions of the desktop window: Windows Explorer at a path, and the native file / folder dialogs.
//
// Only this window can reach them (a browser session has no IFileActions). Nothing here starts a file or a shell: Explorer is started
// with a command line built from a path that was checked first (no quote, no URL, no device namespace).

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;
using Microsoft.Win32;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// Opens Windows Explorer at a path and offers the file and folder dialogs.
/// </summary>
internal sealed class ExplorerFileActions : IFileActions
{
    // 1 while an Explorer start is being prepared: a second click in that time is refused instead of starting a second window.
    private int _opening;

    /// <inheritdoc />
    public void ShowInFolder(string path) => _ = OpenLocationAsync(path);

    /// <inheritdoc />
    public async Task<FileActionResult> OpenLocationAsync(string path)
    {
        if (Interlocked.Exchange(ref _opening, 1) == 1)
        {
            return new FileActionResult(false, "Explorer is already being opened.");
        }

        try
        {
            // the file system is asked on a worker (a dead share must not freeze the window)
            var target = await PathLocator.LocateAsync(path, PathLocator.ProbeFileSystem, PathLocator.DefaultTimeout);
            if (!target.Ok)
            {
                return new FileActionResult(false, target.Message);
            }

            // Explorer's own syntax /select,"<file>" needs the quotes in the argument string; LocateAsync refused a path with a quote.
            var start = new ProcessStartInfo("explorer.exe", PathLocator.ExplorerArguments(target)) { UseShellExecute = false };
            using var process = Process.Start(start);
            return new FileActionResult(true, "");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new FileActionResult(false, "Explorer could not be started: " + ex.Message);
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
        // dialogs belong to the UI thread; the main window is their owner so they stay on top of it
        return await Application.Current.Dispatcher.InvokeAsync(() => Show(kind, folder));
    }

    // Shows the dialog; null when it was cancelled.
    private static string? Show(PathChoice kind, string? folder)
    {
        var owner = Application.Current.MainWindow;
        switch (kind)
        {
            case PathChoice.Folder:
                var folderDialog = new OpenFolderDialog { InitialDirectory = folder ?? "" };
                return folderDialog.ShowDialog(owner) == true ? folderDialog.FolderName : null;
            case PathChoice.SaveFile:
                var saveDialog = new SaveFileDialog { InitialDirectory = folder ?? "", OverwritePrompt = false };
                return saveDialog.ShowDialog(owner) == true ? saveDialog.FileName : null;
            default:
                var openDialog = new OpenFileDialog { InitialDirectory = folder ?? "", CheckFileExists = true };
                return openDialog.ShowDialog(owner) == true ? openDialog.FileName : null;
        }
    }
}
