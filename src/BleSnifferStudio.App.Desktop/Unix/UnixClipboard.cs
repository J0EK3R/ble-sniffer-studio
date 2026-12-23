// Clipboard of the desktop window on Linux and macOS: the platform's command line tool.

using BleSnifferStudio.UI;

namespace BleSnifferStudio.App.Desktop.Unix;

/// <summary>
/// Copies text through the tool the platform offers (pbcopy, wl-copy, xclip, xsel). Without a tool the copy fails cleanly and the UI shows
/// the text for copying by hand, the same as a browser that refuses the clipboard.
/// </summary>
public sealed class UnixClipboard(IPlatformCommands commands, IProcessRunner runner) : IClipboardService
{
    private static readonly TimeSpan CopyWait = TimeSpan.FromSeconds(3);

    /// <inheritdoc />
    public async Task<bool> CopyAsync(string text)
    {
        var call = commands.CopyToClipboard(text);
        return call is not null && (await runner.RunAsync(call, CopyWait)).Succeeded;
    }
}
