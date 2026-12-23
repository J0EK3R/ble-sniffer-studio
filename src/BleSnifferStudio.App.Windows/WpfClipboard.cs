// Clipboard of the desktop window: the native Windows clipboard, so the WebView2 permission prompt is never needed.

using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using BleSnifferStudio.UI;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// Copies text with <see cref="Clipboard"/>. Another program may hold the clipboard open for a moment
/// (CLIPBRD_E_CANT_OPEN), so a failed attempt is repeated a few times.
/// </summary>
internal sealed class WpfClipboard : IClipboardService
{
    private const int Attempts = 5;

    /// <inheritdoc />
    public async Task<bool> CopyAsync(string text)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            try
            {
                // the clipboard needs the UI (STA) thread
                await Application.Current.Dispatcher.InvokeAsync(() => Clipboard.SetText(text));
                return true;
            }
            catch (COMException)
            {
                await Task.Delay(50);
            }
        }

        return false;
    }
}
