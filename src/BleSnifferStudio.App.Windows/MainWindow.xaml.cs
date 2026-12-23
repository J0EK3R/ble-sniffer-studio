// Main window: hosts the shared Razor UI in a BlazorWebView and hands it the services of the running application.

using System;
using System.Threading.Tasks;
using System.Windows;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// The only window of the application.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// Creates the window; <paramref name="services"/> is the desktop scope of the application container (WebView
    /// services plus the <c>StudioContext</c> of this process).
    /// </summary>
    public MainWindow(IServiceProvider services, StartupLog log)
    {
        InitializeComponent();
        WebView.Services = services;
        WebView.BlazorWebViewInitialized += (_, e) =>
        {
            log.Write("webview-initialized");
            e.WebView.CoreWebView2.NavigationCompleted += (_, n) =>
            {
                log.Write(n.IsSuccess ? "navigation-completed" : "navigation-failed: " + n.WebErrorStatus);
                // the UI probe is only for unattended runs; fire and forget, WaitForUiAsync never throws
                if (n.IsSuccess && log.Enabled)
                {
                    _ = WaitForUiAsync(e.WebView.CoreWebView2, log);
                }
            };
        };
    }

    // Writes "ui-rendered" once the navigation bar of MainLayout is in the page (the "Loading..." placeholder and the
    // Blazor error UI are not inside #app nav, so they cannot satisfy it); gives up after 30 s. Never throws: the
    // window may be closed while the script runs.
    private static async Task WaitForUiAsync(Microsoft.Web.WebView2.Core.CoreWebView2 view, StartupLog log)
    {
        try
        {
            for (var i = 0; i < 60; i++)
            {
                var found = await view.ExecuteScriptAsync("document.querySelector('#app nav.nav') !== null");
                if (found == "true")
                {
                    log.Write("ui-rendered");
                    return;
                }

                await Task.Delay(500);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            log.Write("ui-probe-aborted: " + ex.Message);
            return;
        }

        log.Write("ui-not-rendered");
    }
}
