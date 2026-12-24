// The forwarding of the desktop scope into the service collection of a window host (Photino.Blazor on Linux and macOS).

using Autofac;
using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public sealed class DesktopServicesTests
{
    // File actions and clipboard of a window host, as the platform module registers them.
    private sealed class FakeFiles : IFileActions
    {
        public void ShowInFolder(string path)
        {
        }
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public Task<bool> CopyAsync(string text) => Task.FromResult(true);
    }

    private sealed class PlatformModule : Module
    {
        protected override void Load(ContainerBuilder builder)
        {
            builder.RegisterType<FakeFiles>().As<IFileActions>().SingleInstance();
            builder.RegisterType<FakeClipboard>().As<IClipboardService>().SingleInstance();
        }
    }

    /// <summary>
    /// The window host gets the desktop context: no login, file manager and clipboard of the platform, the engine of the application.
    /// </summary>
    [Fact]
    public async Task ForwardedContextIsTheDesktopOne()
    {
        await using var rig = await HostRig.StartAsync(web: true, modules: new PlatformModule());
        var services = new ServiceCollection();
        rig.App.AddDesktopServices(services);
        using var provider = services.BuildServiceProvider();

        var context = provider.GetRequiredService<StudioContext>();
        Assert.True(context.Desktop);
        Assert.False(context.Info.AuthRequired);
        Assert.IsType<FakeFiles>(context.Files);
        Assert.IsType<FakeClipboard>(context.Clipboard);
        Assert.Same(rig.App.Engine, context.Engine);
        Assert.True(rig.App.Context.Info.AuthRequired); // the browser's context is untouched
        Assert.False(rig.App.Context.Desktop);
    }

    /// <summary>
    /// The edit state of the Settings page is one per window and works on the desktop context.
    /// </summary>
    [Fact]
    public async Task SettingsStateIsOnePerWindow()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        var services = new ServiceCollection();
        rig.App.AddDesktopServices(services);
        using var provider = services.BuildServiceProvider();

        var draft = provider.GetRequiredService<SettingsDraft>();
        Assert.Same(draft, provider.GetRequiredService<SettingsDraft>());
        using var page = provider.CreateScope(); // a page attach of the WebView creates a scope: the state stays the window's
        Assert.Same(draft, page.ServiceProvider.GetRequiredService<SettingsDraft>());
        Assert.NotNull(provider.GetRequiredService<SettingsViewState>());
        draft.Load();
        Assert.NotNull(draft.View);
    }

    /// <summary>
    /// The window works without a listener (--no-mcp): the context exists and says so.
    /// </summary>
    [Fact]
    public async Task WorksWithoutAListener()
    {
        await using var rig = await HostRig.StartAsync(tweak: s => s.Mcp.Enabled = false);
        var services = new ServiceCollection();
        rig.App.AddDesktopServices(services);
        using var provider = services.BuildServiceProvider();
        var context = provider.GetRequiredService<StudioContext>();
        Assert.True(context.Desktop);
        Assert.Null(context.Info.McpUrl);
    }

    /// <summary>
    /// The scope of the window ends with the application: the forwarded services are disposed at the stop.
    /// </summary>
    [Fact]
    public async Task ScopeEndsWithTheApplication()
    {
        var rig = await HostRig.StartAsync(web: true);
        var services = new ServiceCollection();
        rig.App.AddDesktopServices(services);
        using var provider = services.BuildServiceProvider();
        var draft = provider.GetRequiredService<SettingsDraft>();
        await rig.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => provider.GetRequiredService<SettingsViewState>());
        Assert.NotNull(draft);
    }
}
