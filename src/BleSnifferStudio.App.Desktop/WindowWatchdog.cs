// Detects a window that is open but never shows the UI (a dead web view) and tells the operator what to do.

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// Set by <see cref="UiProbe"/> as soon as the navigation bar of the shared layout is in the page.
/// </summary>
public sealed class WindowHealth
{
    private int _rendered;

    /// <summary>
    /// True once the UI has been seen in the page.
    /// </summary>
    public bool Rendered => Volatile.Read(ref _rendered) == 1;

    /// <summary>
    /// Records that the UI is up.
    /// </summary>
    public void MarkRendered() => Interlocked.Exchange(ref _rendered, 1);
}

/// <summary>
/// A blank window raises no exception: on Ubuntu 24.04 the AppArmor restriction of unprivileged user namespaces stops the sandbox of the WebKit web
/// process, the window stays empty and the fallback never triggers. This watchdog reports that case after a timeout (stderr and startup log), once.
/// It never changes anything (the sandbox stays on) and writes no login code.
/// </summary>
public static class WindowWatchdog
{
    /// <summary>
    /// How long the UI may take before the message is written.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The message for the operator.
    /// </summary>
    /// <param name="browserUrl">Address of the web UI of this process (no login code), or null when there is no listener.</param>
    public static string Message(string? browserUrl) =>
        "ble-sniffer-studio: the window is open but the UI did not appear within 20 seconds. On Linux a common cause is the web view sandbox " +
        "(Ubuntu 24.04 restricts user namespaces through AppArmor); see docs/linux.md, section \"Blank window\"." +
        (browserUrl is null ? "" : $" The program keeps running: the web UI is at {browserUrl} (log in with the link the headless program 'ble-sniffer-studio' prints, or with the token).");

    /// <summary>
    /// Starts the timer; after <paramref name="timeout"/> without <see cref="WindowHealth.Rendered"/> the message is written once.
    /// </summary>
    /// <param name="health">Whether the UI was seen.</param>
    /// <param name="log">Startup log (line <c>watchdog:</c>).</param>
    /// <param name="browserUrl">Address for the message, or null.</param>
    /// <param name="timeout">Wait before reporting.</param>
    /// <param name="write">Where the message goes (standard error).</param>
    /// <param name="cancel">Cancelled when the window closes.</param>
    public static Task Start(WindowHealth health, StartupLog log, string? browserUrl, TimeSpan timeout, Action<string> write, CancellationToken cancel) =>
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(timeout, cancel);
            }
            catch (OperationCanceledException)
            {
                return; // the window was closed first
            }

            if (!health.Rendered)
            {
                var message = Message(browserUrl);
                write(message);
                log.Write("watchdog: " + message);
            }
        }, CancellationToken.None);
}
