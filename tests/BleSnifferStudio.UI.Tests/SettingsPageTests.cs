// Component tests of the Settings page: every catalog key is offered, locked values, advanced area, LAN helper, save.

using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Pages;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

public sealed class SettingsPageTests : BunitContext
{
    // Shows the defaults of the model; records what is saved.
    private sealed class FakeSettings(string lockedId = "") : ISettingsAccess
    {
        public Dictionary<string, string>? Saved { get; private set; }

        public bool Acknowledged { get; private set; }

        public SettingsView View() => new("/home/u/.config/ble-sniffer-studio/config.toml", false, "no config file yet: it is created here when you save", "/home/u/.config/ble-sniffer-studio",
            "/home/u/recordings", "/home/u/.config/ble-sniffer-studio/mcp-token.txt",
            [.. SettingsCatalog.Fields.Select(f => new FieldView(f, Text(f), f.Id == lockedId ? "command line or environment" : "default", f.Id == lockedId, false))], Notice);

        public Task<SaveOutcome> SaveAsync(IReadOnlyDictionary<string, string> values, bool acknowledgedPlainHttp)
        {
            Saved = new Dictionary<string, string>(values);
            Acknowledged = acknowledgedPlainHttp;
            return Task.FromResult(new SaveOutcome(true, "Saved to the test file.", []));
        }

        public string? PasswordSet { get; private set; }

        public bool Unreadable { get; set; }

        public string? Notice { get; set; }

        public MqttPasswordView MqttPassword() => new(false, PasswordSet is not null, Unreadable);

        public Task<SaveOutcome> SetMqttPasswordAsync(string? password, bool remove)
        {
            PasswordSet = remove ? null : password;
            return Task.FromResult(new SaveOutcome(true, "Password stored.", []));
        }

        public Dictionary<string, string>? Tested { get; private set; }

        public Task<ConnectionTestResult> TestMqttAsync(IReadOnlyDictionary<string, string> values, string? typedPassword)
        {
            Tested = new Dictionary<string, string>(values);
            return Task.FromResult(new ConnectionTestResult(true, "Connected to the test broker."));
        }

        private static string Text(SettingField f) => f.Get(new Settings()) switch
        {
            null => "",
            System.Text.Json.Nodes.JsonArray a => string.Join(", ", a.Select(i => i?.ToString())),
            { } v => v.ToString().ToLowerInvariant() is "true" or "false" ? v.ToString().ToLowerInvariant() : v.ToString(),
        };
    }

    private async Task<(IRenderedComponent<SettingsPage> Cut, FakeSettings Fake)> RenderAsync(string locked = "", bool unreadable = false, string? notice = null)
    {
        var rig = await EngineRig.CreateAsync();
        var fake = new FakeSettings(locked) { Unreadable = unreadable, Notice = notice };
        Services.AddSingleton(new StudioContext(rig.Engine, new ActivityLog(), new StudioInfoView("http://127.0.0.1:8780/mcp", true, "x", rig.Dir, null), null, null,
            Configuration: fake));
        JSInterop.Mode = JSRuntimeMode.Loose;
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
    }

    /// <summary>
    /// Each setting says when it applies; a value set by the command line or the environment is disabled and marked.
    /// </summary>
    [Fact]
    public async Task LockedFieldsAreDisabledAndLabelled()
    {
        var (cut, _) = await RenderAsync("mcp.port");
        var port = cut.Find("[data-key='mcp.port']");
        Assert.Contains("set by command line or environment", port.TextContent);
        Assert.True(port.QuerySelector("input")!.HasAttribute("disabled"));
        Assert.Contains("needs a restart", port.TextContent);
        Assert.Contains("applies at once", cut.Find("[data-key='sniffer.port']").TextContent);
        Assert.False(cut.Find("[data-key='mcp.host']").QuerySelector("input")!.HasAttribute("disabled"));
    }

    /// <summary>
    /// Switching LAN access on takes one click, shows the firewall command and needs the plain-HTTP confirmation.
    /// </summary>
    [Fact]
    public async Task LanHelperOffersTheFirewallCommandAndSendsTheConfirmation()
    {
        var (cut, fake) = await RenderAsync();
        Assert.Empty(cut.FindAll("#firewall-command"));
        cut.FindAll("button").Single(b => b.TextContent.StartsWith("Allow other PCs")).Click();
        Assert.Contains("New-NetFirewallRule", cut.Find("#firewall-command").TextContent);
        Assert.Contains("-LocalPort 8780", cut.Find("#firewall-command").TextContent);
        cut.Find("#ack-http").Change(true);
        cut.Find("#card-mcp-and-web-listener button.primary").Click();
        Assert.Equal("0.0.0.0", fake.Saved!["mcp.host"]);
        Assert.True(fake.Acknowledged);
        Assert.Contains("Saved to the test file.", cut.Find("#card-mcp-and-web-listener [role=status]").TextContent);
    }

    /// <summary>
    /// Edited values are what Save sends.
    /// </summary>
    [Fact]
    public async Task SaveSendsTheEditedValues()
    {
        var (cut, fake) = await RenderAsync();
        cut.Find("#f-sniffer\\.record_dir").Change("/data/rec");
        cut.Find("#f-sniffer\\.autostart").Change(false);
        cut.Find("#card-dongle-and-capture button.primary").Click();
        Assert.Equal("/data/rec", fake.Saved!["sniffer.record_dir"]);
        Assert.Equal("false", fake.Saved["sniffer.autostart"]);
    }

    /// <summary>
    /// The MQTT password is written but never rendered; saving clears the field and sends the typed value to the service only.
    /// </summary>
    [Fact]
    public async Task MqttPasswordIsWriteOnly()
    {
        var (cut, fake) = await RenderAsync();
        Assert.Contains("No password is stored", cut.Find("#mqtt-password-state").TextContent);
        cut.Find("#mqtt-password").Input("s3cret-pass");
        cut.FindAll("button").Single(b => b.TextContent == "Save password").Click();
        Assert.Equal("s3cret-pass", fake.PasswordSet);
        Assert.DoesNotContain("s3cret-pass", cut.Markup);
        Assert.Contains("A password is stored", cut.Find("#mqtt-password-state").TextContent);
        cut.FindAll("button").Single(b => b.TextContent == "Remove password").Click();
        Assert.Null(fake.PasswordSet);
    }

    /// <summary>
    /// The connection test sends the values of the card and shows the result.
    /// </summary>
    [Fact]
    public async Task MqttTestShowsTheResult()
    {
        var (cut, fake) = await RenderAsync();
        cut.FindAll("button").Single(b => b.TextContent == "Test connection").Click();
        Assert.Equal("Connected to the test broker.", cut.Find("#mqtt-test-result").TextContent);
        Assert.Contains("mqtt.host", fake.Tested!.Keys);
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
