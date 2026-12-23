// Component tests of the Settings page: every catalog key is offered, locked values, advanced area, LAN helper, one save bar.

using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Pages;
using BleSnifferStudio.UI.Tests.SettingsPanel;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

public sealed class SettingsPageTests : BunitContext
{
    private async Task<(IRenderedComponent<SettingsPage> Cut, FakeSettingsAccess Fake)> RenderAsync(string locked = "", bool unreadable = false, string? notice = null)
    {
        var rig = await EngineRig.CreateAsync();
        var fake = new FakeSettingsAccess(locked) { Unreadable = unreadable, Notice = notice };
        this.AddStudio(rig.Engine, rig.Dir, fake);
        return (Render<SettingsPage>(), fake);
    }

    /// <summary>
    /// Every field of the catalog is on the page (advanced ones inside the collapsed area), so a new key cannot be missing.
    /// </summary>
    [Fact]
    public async Task EveryCatalogFieldIsOnThePage()
    {
        var (cut, _) = await RenderAsync();
        foreach (var field in SettingsCatalog.Fields)
        {
            var row = cut.Find($"[data-key='{field.Id}']");
            Assert.Equal(field.Advanced, row.ParentElement!.TagName == "DETAILS"); // advanced: collapsed area, common: visible
        }

        Assert.Contains("config.toml", cut.Markup);
        Assert.Contains("no config file yet", cut.Markup);
        Assert.Equal(SettingsCatalog.Fields.Count, cut.FindAll("[data-key]").Count); // none twice
    }

    /// <summary>
    /// A setting that needs a restart says so; a value set by the command line or the environment is disabled and marked.
    /// </summary>
    [Fact]
    public async Task LockedFieldsAreDisabledAndLabelled()
    {
        var (cut, _) = await RenderAsync("mcp.port");
        var port = cut.Find("[data-key='mcp.port']");
        Assert.Contains("set by command line or environment", port.TextContent);
        Assert.True(port.QuerySelector("input")!.HasAttribute("disabled"));
        Assert.Contains("needs a restart", port.TextContent);
        Assert.DoesNotContain("needs a restart", cut.Find("[data-key='sniffer.port']").TextContent);
        Assert.False(cut.Find("[data-key='mcp.host']").QuerySelector("input")!.HasAttribute("disabled"));
    }

    /// <summary>
    /// Switching LAN access on takes one click, shows the firewall command and needs the plain-HTTP confirmation; the bar saves it.
    /// </summary>
    [Fact]
    public async Task LanHelperOffersTheFirewallCommandAndSendsTheConfirmation()
    {
        var (cut, fake) = await RenderAsync();
        Assert.Empty(cut.FindAll("#firewall-command"));
        await cut.FindAll("button").Single(b => b.TextContent.StartsWith("Allow other PCs")).ClickAsync();
        Assert.Contains("-LocalPort 8780", cut.Find("#firewall-command").TextContent);
        cut.Find("#ack-http").Change(true);
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Single(fake.Saves));
        Assert.Equal("0.0.0.0", fake.Saves[0].Values["mcp.host"]);
        Assert.True(fake.Saves[0].AcknowledgedPlainHttp);
        Assert.Contains("Saved to the test file.", cut.Find("#savebar").TextContent);
    }

    /// <summary>
    /// No change, no bar content; an edit shows "1 change"; Save sends only the edited values; Discard drops them.
    /// </summary>
    [Fact]
    public async Task SaveBarFollowsTheEdits()
    {
        var (cut, fake) = await RenderAsync();
        Assert.Contains("empty", cut.Find("#savebar").ClassList);
        cut.Find("#f-sniffer\\.record_dir").Change("/data/rec");
        cut.Find("#f-sniffer\\.autostart").Change(false);
        Assert.Equal("2 changes", cut.Find("#savebar-count").TextContent);
        Assert.Contains("restart needed", cut.Find("#savebar").TextContent);
        await cut.Find("#savebar-discard").ClickAsync();
        Assert.Contains("empty", cut.Find("#savebar").ClassList);
        Assert.Equal("true", cut.Find("#f-sniffer\\.autostart").GetAttribute("checked") is null ? "false" : "true");

        cut.Find("#f-sniffer\\.record_dir").Change("/data/rec");
        cut.Find("#f-sniffer\\.autostart").Change(false);
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Single(fake.Saves));
        Assert.Equal("/data/rec", fake.Saves[0].Values["sniffer.record_dir"]);
        Assert.Equal("false", fake.Saves[0].Values["sniffer.autostart"]);
        Assert.Equal(2, fake.Saves[0].Values.Count);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#savebar-count")));
    }

    /// <summary>
    /// The MQTT password is written but never rendered; Save sends it with the other changes and clears the field.
    /// </summary>
    [Fact]
    public async Task MqttPasswordIsWriteOnly()
    {
        var (cut, fake) = await RenderAsync();
        Assert.Contains("No password is stored", cut.Find("#mqtt-password-state").TextContent);
        cut.Find("#mqtt-password").Input("s3cret-pass");
        Assert.DoesNotContain("s3cret-pass", cut.Markup);
        Assert.Contains("not saved yet", cut.Find("#mqtt-password-pending").TextContent);
        cut.Find("#f-mqtt\\.host").Change("broker.example");
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Single(fake.Saves));
        Assert.Equal("s3cret-pass", fake.Saves[0].Password.Text);
        Assert.Equal("broker.example", fake.Saves[0].Values["mqtt.host"]);
        Assert.DoesNotContain("s3cret-pass", cut.Markup);
        cut.WaitForAssertion(() => Assert.Contains("A password is stored", cut.Find("#mqtt-password-state").TextContent));
        Assert.Empty(cut.FindAll("#mqtt-password-pending"));
        await cut.FindAll("button").Single(b => b.TextContent == "Remove password").ClickAsync();
        Assert.Contains("will be removed", cut.Find("#mqtt-password-pending").TextContent);
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Null(fake.PasswordSet));
    }

    /// <summary>
    /// The connection test sends the values of the draft (also unsaved) and the typed password and shows the result.
    /// </summary>
    [Fact]
    public async Task MqttTestUsesTheDraft()
    {
        var (cut, fake) = await RenderAsync();
        cut.Find("#f-mqtt\\.host").Change("other-broker");
        cut.Find("#mqtt-password").Input("tYp3d-secret");
        await cut.FindAll("button").Single(b => b.TextContent == "Test connection").ClickAsync();
        cut.WaitForAssertion(() => Assert.Equal("Connected to the test broker.", cut.Find("#mqtt-test-result").TextContent));
        Assert.Equal("other-broker", fake.Tested!["mqtt.host"]);
        Assert.Equal("tYp3d-secret", fake.TestedPassword);
        Assert.DoesNotContain("tYp3d-secret", cut.Markup);
    }

    /// <summary>
    /// An unreadable stored password is explained and can be replaced or removed.
    /// </summary>
    [Fact]
    public async Task UnreadablePasswordAsksForANewOne()
    {
        var (cut, _) = await RenderAsync(unreadable: true);
        Assert.Contains("cannot be read", cut.Find("#mqtt-password-state").TextContent);
        Assert.Contains(cut.FindAll("button"), b => b.TextContent == "Remove password");
    }

    /// <summary>
    /// A refused save shows the message in the bar, keeps the draft, and takes the operator to the field at fault (advanced area opened).
    /// </summary>
    [Fact]
    public async Task RefusedSaveShowsTheMessageAndFocusesTheField()
    {
        var (cut, fake) = await RenderAsync();
        fake.Next = new SaveOutcome(false, "[mqtt] keepalive: expected a whole number", [], "mqtt.keepalive");
        cut.Find("#f-mqtt\\.keepalive").Change("abc");
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("keepalive", cut.Find("#savebar-error").TextContent));
        Assert.True(cut.Find("[data-key='mqtt.keepalive']").ParentElement!.HasAttribute("open"));
        JSInterop.VerifyInvoke("studio.focus");
        Assert.Contains("1 change", cut.Find("#savebar-count").TextContent);
        Assert.Equal("abc", cut.Find("#f-mqtt\\.keepalive").GetAttribute("value"));
    }

    /// <summary>
    /// A port name in the serial field of an entry is refused on the page, nothing is sent, and the entry is named.
    /// </summary>
    [Fact]
    public async Task PortNameInTheSerialFieldIsRefusedBeforeSending()
    {
        var (cut, fake) = await RenderAsync();
        await cut.FindAll("button").First(b => b.TextContent == "Add").ClickAsync();
        cut.Find("input[aria-label='serial of d1']").Change("COM8");
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("port field", cut.Find("#savebar-error").TextContent));
        Assert.Empty(fake.Saves);
    }

    /// <summary>
    /// Before the first save of a hand-written file the page says its comments move to the .orig copy.
    /// </summary>
    [Fact]
    public async Task FirstSaveNoticeIsShown()
    {
        var (cut, _) = await RenderAsync(notice: "kept once as config.toml.orig");
        Assert.Contains("config.toml.orig", cut.Find("#first-save-notice").TextContent);
    }

    /// <summary>
    /// No notice, no warning block.
    /// </summary>
    [Fact]
    public async Task NoNoticeWhenNotNeeded()
    {
        var (cut, _) = await RenderAsync();
        Assert.Empty(cut.FindAll("#first-save-notice"));
    }
}
