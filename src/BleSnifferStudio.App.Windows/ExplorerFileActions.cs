// Local file actions of the desktop window (the pages cannot download files inside the WebView).

using System.Diagnostics;
using System.IO;
using BleSnifferStudio.UI;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// Opens Windows Explorer with a recording selected.
/// </summary>
internal sealed class ExplorerFileActions : IFileActions
{
    /// <inheritdoc />
    public void ShowInFolder(string path)
    {
        var full = Path.GetFullPath(path);
        // explorer's own syntax: /select,"<file>" (the quotes are part of one argument)
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = false });
    }
}
