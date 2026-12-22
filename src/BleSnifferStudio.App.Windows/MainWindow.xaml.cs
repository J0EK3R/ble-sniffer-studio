// Main window: hosts the shared Razor UI in a BlazorWebView and hands it the services of the running application.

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
    public MainWindow(StudioContext context)
    {
        InitializeComponent();
        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
        services.AddSingleton(context);
        WebView.Services = services.BuildServiceProvider();
    }
}
