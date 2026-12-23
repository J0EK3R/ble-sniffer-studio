// Main window: hosts the shared Razor UI in a BlazorWebView and hands it the services of the running application.

using System;
using System.Threading.Tasks;
using System.Windows;
using BleSnifferStudio.UI;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// The only window of the application.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// Creates the window; <paramref name="context"/> is what the pages talk to (the engine of this process).
    /// </summary>
    public MainWindow(StudioContext context, StartupLog log)
    {
        InitializeComponent();
        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
        services.AddSingleton(context);
        WebView.Services = services.BuildServiceProvider();
        WebView.BlazorWebViewInitialized += (_, e) =>
        {
            log.Write("webview-initialized");
            e.WebView.CoreWebView2.NavigationCompleted += async (_, n) =>
            {
                log.Write(n.IsSuccess ? "navigation-completed" : "navigation-failed: " + n.WebErrorStatus);
                if (n.IsSuccess)
                {
                    await WaitForUiAsync(e.WebView.CoreWebView2, log);
                }
            };
        };
    }

    // Writes "ui-rendered" once the Razor root component has put its markup into #app (up to 30 s).
    private static async Task WaitForUiAsync(Microsoft.Web.WebView2.Core.CoreWebView2 view, StartupLog log)
    {
        for (var i = 0; i < 60; i++)
        {
            var count = await view.ExecuteScriptAsync("document.getElementById('app')?.children.length ?? 0");
            if (count != "0")
            {
                log.Write("ui-rendered");
                return;
            }

            await Task.Delay(500);
        }

        log.Write("ui-not-rendered");
    }
}
