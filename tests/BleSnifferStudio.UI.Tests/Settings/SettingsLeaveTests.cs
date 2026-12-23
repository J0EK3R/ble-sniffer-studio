// Leaving the Settings page with unsaved changes asks first; moving inside Settings never does.

using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Pages;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests.SettingsPanel;

public sealed class SettingsLeaveTests : BunitContext
{
    private async Task<(IRenderedComponent<SettingsPage> Cut, FakeSettingsAccess Fake, NavigationManager Nav)> RenderAsync()
    {
        var rig = await EngineRig.CreateAsync();
        var fake = new FakeSettingsAccess();
        this.AddStudio(rig.Engine, rig.Dir, fake);
        var cut = Render<SettingsPage>(p => p.Add(x => x.Path, "mqtt/broker"));
        return (cut, fake, Services.GetRequiredService<NavigationManager>());
    }

    /// <summary>
    /// Without changes leaving is free; moving to another node of Settings is never asked about.
    /// </summary>
    [Fact]
    public async Task NoQuestionWithoutChanges()
    {
        var (cut, _, nav) = await RenderAsync();
        nav.NavigateTo("status");
        cut.WaitForAssertion(() => Assert.EndsWith("/status", nav.Uri));
        Assert.Empty(cut.FindAll("#leave-dialog"));
    }

    /// <summary>
    /// Moving to another node of Settings with changes is never asked about (the draft is kept).
    /// </summary>
    [Fact]
    public async Task NoQuestionInsideSettings()
    {
        var (cut, _, nav) = await RenderAsync();
        cut.Find("#f-mqtt\\.host").Change("x");
        nav.NavigateTo("settings/capture/buffer");
        cut.WaitForAssertion(() => Assert.EndsWith("/settings/capture/buffer", nav.Uri));
        Assert.Empty(cut.FindAll("#leave-dialog"));
    }

    /// <summary>
    /// With changes, leaving is stopped and the three choices appear; Stay keeps everything.
    /// </summary>
    [Fact]
    public async Task UnsavedChangesStopLeavingAndStayKeepsThem()
    {
        var (cut, _, nav) = await RenderAsync();
        cut.Find("#f-mqtt\\.host").Change("x");
        var before = nav.Uri;
        nav.NavigateTo("status");
        cut.WaitForAssertion(() => Assert.Contains("1 unsaved change", cut.Find("#leave-title").TextContent));
        Assert.Equal(before, nav.Uri);
        Assert.Equal("alertdialog", cut.Find("#leave-dialog").GetAttribute("role"));
        await cut.Find("#leave-stay").ClickAsync();
        Assert.Empty(cut.FindAll("#leave-dialog"));
        Assert.Equal(before, nav.Uri);
        Assert.Contains("1 change", cut.Find("#savebar-count").TextContent);
    }

    /// <summary>
    /// Discard and leave drops the draft and goes.
    /// </summary>
    [Fact]
    public async Task DiscardAndLeave()
    {
        var (cut, fake, nav) = await RenderAsync();
        cut.Find("#f-mqtt\\.host").Change("x");
        nav.NavigateTo("status");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#leave-discard")));
        await cut.Find("#leave-discard").ClickAsync();
        cut.WaitForAssertion(() => Assert.EndsWith("/status", nav.Uri));
        Assert.Empty(fake.Saves);
    }

    /// <summary>
    /// Save and leave saves first and goes only when it worked; a refusal stays and shows the setting.
    /// </summary>
    [Fact]
    public async Task SaveAndLeave()
    {
        var (cut, fake, nav) = await RenderAsync();
        cut.Find("#f-mqtt\\.host").Change("y");
        nav.NavigateTo("devices");
        fake.Next = new SaveOutcome(false, "no", [], "mqtt.host");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#leave-save")));
        await cut.Find("#leave-save").ClickAsync();
        Assert.DoesNotContain("/devices", nav.Uri); // refused: stay, the setting is shown
        Assert.Empty(cut.FindAll("#leave-dialog"));
        fake.Next = new SaveOutcome(true, "ok", []);
        nav.NavigateTo("devices");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#leave-save")));
        await cut.Find("#leave-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.EndsWith("/devices", nav.Uri));
        Assert.Equal(2, fake.Saves.Count);
    }
}
