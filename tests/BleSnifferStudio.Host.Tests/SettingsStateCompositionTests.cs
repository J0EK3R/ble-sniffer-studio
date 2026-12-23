// The edit state of the Settings page is registered per scope (one per browser tab, one for the desktop window) in the one container.

using Autofac;
using BleSnifferStudio.UI;
using BleSnifferStudio.UI.SettingsPanel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public sealed class SettingsStateCompositionTests
{
    /// <summary>
    /// Two scopes (two tabs) get their own draft and view state; inside one scope the instance is shared; both use the shared context.
    /// </summary>
    [Fact]
    public async Task EveryScopeGetsItsOwnDraft()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        await using var tabA = rig.App.Container.BeginLifetimeScope();
        await using var tabB = rig.App.Container.BeginLifetimeScope();
        Assert.Same(tabA.Resolve<SettingsDraft>(), tabA.Resolve<SettingsDraft>());
        Assert.NotSame(tabA.Resolve<SettingsDraft>(), tabB.Resolve<SettingsDraft>());
        Assert.NotSame(tabA.Resolve<SettingsViewState>(), tabB.Resolve<SettingsViewState>());
        Assert.NotNull(tabA.Resolve<SettingsDraft>().Access); // wired to the real settings service
    }

    /// <summary>
    /// The services of the desktop window (a scope of the same container) resolve the draft too, and it sees the desktop context.
    /// </summary>
    [Fact]
    public async Task TheDesktopWindowResolvesTheDraft()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        var services = rig.App.CreateDesktopServices(_ => { });
        using var scope = services.CreateScope();
        var draft = scope.ServiceProvider.GetRequiredService<SettingsDraft>();
        Assert.Same(draft, scope.ServiceProvider.GetRequiredService<SettingsDraft>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<SettingsViewState>());
        draft.Load();
        Assert.NotNull(draft.View);
    }
}
