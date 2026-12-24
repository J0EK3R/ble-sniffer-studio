// The native window: Photino.Blazor hosts the shared Razor UI in WebKitGTK (Linux) or WKWebView (macOS), in-process.

using BleSnifferStudio.App.Desktop.Unix;
using BleSnifferStudio.Host;
using Microsoft.Extensions.DependencyInjection;
using Photino.Blazor;

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// Creates the window, wires the services of the desktop scope into it and runs its message loop on the calling thread (GTK and Cocoa need the
/// main thread). The page talks to the engine in-process: no login, no listener needed.
/// </summary>
public static class PhotinoWindowHost
{
    private const string Title = "ble-sniffer-studio";

    /// <summary>
    /// Shows the window and blocks until it is closed (by the user or by <paramref name="stop"/>).
    /// </summary>
    /// <param name="studio">The started application.</param>
    /// <param name="dialogs">Gets the window for the choose dialogs.</param>
    /// <param name="log">Startup milestones.</param>
    /// <param name="stop">Cancelled on SIGTERM / SIGINT: closes the window.</param>
    public static void Run(StudioApp studio, WindowDialogs dialogs, StartupLog log, CancellationToken stop)
    {
        var builder = PhotinoBlazorAppBuilder.CreateDefault();
        studio.AddDesktopServices(builder.Services); // StudioContext and the settings state of this window
        var health = new WindowHealth();
        builder.Services.AddSingleton(log);
        builder.Services.AddSingleton(health);
        builder.RootComponents.Add<DesktopRoot>("#app");

        var app = builder.Build(); // creates the native window object: a missing library fails here
        var window = app.MainWindow;
        window.LogVerbosity = 0; // Photino prints every window call otherwise
        window.SetTitle(Title).SetUseOsDefaultSize(false).SetSize(1280, 800).SetMinSize(640, 480).SetUseOsDefaultLocation(true);
        var icon = Path.Combine(AppContext.BaseDirectory, "app-icon.png");
        if (File.Exists(icon))
        {
            window.SetIconFile(icon); // the title bar / task bar icon on Linux; macOS takes the one of the app bundle
        }

        dialogs.Attach(window);
        using var windowOpen = CancellationTokenSource.CreateLinkedTokenSource(stop); // cancelled when the window is gone
        window.WindowCreated += (_, _) =>
        {
            log.Write("window-shown");
            _ = WindowWatchdog.Start(health, log, BrowserUrl(studio), WindowWatchdog.DefaultTimeout, Console.Error.WriteLine, windowOpen.Token);
        };
        // the first message of the page is the Blazor start handshake: the web view is up and runs our script
        var first = 0;
        window.WebMessageReceived += (_, _) =>
        {
            if (Interlocked.Exchange(ref first, 1) == 0)
            {
                log.Write("webview-initialized");
            }
        };

        using var closeOnStop = stop.Register(() => window.Invoke(window.Close));
        if (!stop.IsCancellationRequested)
        {
            app.Run(); // blocks until the window is closed
        }

        windowOpen.Cancel();
    }

    // The address of the web UI of this process without any login code; null without a listener.
    private static string? BrowserUrl(StudioApp studio) =>
        studio.Port == 0 || studio.Context.Info.McpUrl is not { } mcp ? null : new Uri(mcp).GetLeftPart(UriPartial.Authority) + "/";
}
