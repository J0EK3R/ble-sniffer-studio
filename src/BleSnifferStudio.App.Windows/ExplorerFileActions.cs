// Local file actions of the desktop window: Windows Explorer at a path, and the native file / folder dialogs.
//
// Only this window can reach them (a browser session has no IFileActions). Nothing here starts a file or a shell: Explorer is started
// with the path as ONE argument, never through a command line built from text.

using System;
using System.Diagnostics;
using System.IO;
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
    /// <inheritdoc />
    public void ShowInFolder(string path) => OpenLocation(path);

    /// <inheritdoc />
    public FileActionResult OpenLocation(string path)
    {
        var target = PathLocator.Locate(path, PathLocator.ProbeFileSystem, PathLocator.DefaultTimeout);
        if (!target.Ok)
        {
            return new FileActionResult(false, target.Message);
        }

        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        // a file is selected in its folder (explorer's own syntax /select,<file> as one argument); a folder is opened. The path
        // is always rooted (GetFullPath), so it cannot be taken for a switch.
        start.ArgumentList.Add(target.Kind == PathKind.File ? "/select," + target.Path : target.Path);
        try
        {
            using var process = Process.Start(start);
            return new FileActionResult(true, "");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new FileActionResult(false, "Explorer could not be started: " + ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<string?> ChooseAsync(PathChoice kind, string? startPath)
    {
        var folder = PathLocator.StartFolder(startPath, PathLocator.ProbeFileSystem);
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
