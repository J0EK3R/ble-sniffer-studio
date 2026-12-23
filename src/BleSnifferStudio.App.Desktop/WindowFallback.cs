// Floor C: what the app does when the native window cannot be shown.

using BleSnifferStudio.App.Desktop.Unix;
using BleSnifferStudio.Host;

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// The app keeps its host (MCP, MQTT, web UI) running and tells the operator how to continue: with a display and a web UI the default
/// browser is opened with a one-time login link; otherwise the message points to the headless program. Nothing here is a crash.
/// </summary>
public static class WindowFallback
{
    /// <summary>
    /// What to do without a window.
    /// </summary>
    /// <param name="Message">Text for the operator (standard error and startup log).</param>
    /// <param name="OpenBrowser">True when a login link can be opened in the browser and the host stays up until stopped.</param>
    public sealed record Plan(string Message, bool OpenBrowser);

    /// <summary>
    /// Decides the fallback. A browser is only worth opening when there is a display and a web UI with a login link.
    /// </summary>
    /// <param name="reason">Why there is no window.</param>
    /// <param name="hasDisplay">A graphical session exists.</param>
    /// <param name="loginLinks">The one-time login links of the running host (empty without web UI).</param>
    public static Plan Decide(string reason, bool hasDisplay, IReadOnlyList<string> loginLinks)
    {
        if (hasDisplay && loginLinks.Count > 0)
        {
            return new Plan($"ble-sniffer-studio: {reason}. Opening the web UI in the default browser instead; close it with Ctrl+C here.", true);
        }

        return new Plan($"ble-sniffer-studio: {reason}. Use the headless program 'ble-sniffer-studio' (web UI and MCP) or install the missing " +
            "libraries listed in the README of this package.", false);
    }

    /// <summary>
    /// Applies the plan; returns the exit code (0 after a browser session that ended with Ctrl+C / SIGTERM, 3 when nothing could be shown).
    /// </summary>
    /// <param name="studio">The started application.</param>
    /// <param name="commands">Platform commands (display, open a URL).</param>
    /// <param name="runner">Starts the browser.</param>
    /// <param name="log">Startup log.</param>
    /// <param name="stop">Cancelled on SIGTERM / SIGINT.</param>
    /// <param name="reason">Why there is no window.</param>
    public static int Run(StudioApp studio, IPlatformCommands commands, IProcessRunner runner, StartupLog log, CancellationToken stop, string reason)
    {
        var links = commands.HasDisplay ? studio.CreateLoginLinks(TimeSpan.FromMinutes(10)) : [];
        var plan = Decide(reason, commands.HasDisplay, links);
        Console.Error.WriteLine(plan.Message);
        log.Write("window-unavailable: " + reason);
        if (!plan.OpenBrowser)
        {
            return 3;
        }

        // the link is a secret: it goes to the browser only, never to the log
        var opened = runner.RunAsync(commands.OpenUrl(links[0]), TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        if (!opened.Succeeded)
        {
            Console.Error.WriteLine("ble-sniffer-studio: the browser could not be started: " + opened.Error);
            return 3;
        }

        stop.WaitHandle.WaitOne();
        return 0;
    }
}
