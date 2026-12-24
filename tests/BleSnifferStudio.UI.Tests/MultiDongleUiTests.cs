// Component tests of the pages with several simulated dongles (and the single dongle behaviour they must not change).

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using BleSnifferStudio.UI.Layout;
using BleSnifferStudio.UI.Pages;
using BleSnifferStudio.UI.SettingsPanel;
using BleSnifferStudio.UI.Tests.SettingsPanel;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

public sealed class MultiDongleUiTests : BunitContext
{
    private const int NoRefreshMs = 3_600_000; // no refresh tick may replace an event handler between a lookup and a click

    // Records the entries the Settings card saves and the startup configuration saves.
    private sealed class FakeConfig : ISettingsAccess, IStartupConfigSaver
    {
        public IReadOnlyList<DongleEntry>? SavedEntries { get; private set; }

        public (JsonObject Initial, string? Dongle)? SavedInitial { get; private set; }

        public List<DongleEntry> Existing { get; } = [new("d1", "Left", "AAA", null, true)];

        public SettingsView View() => new("c.toml", false, "none", "/d", "/r", "/t", []);

        public Task<SaveOutcome> SaveAsync(IReadOnlyDictionary<string, string> values, bool acknowledgedPlainHttp) => Task.FromResult(new SaveOutcome(true, "ok", []));

        public MqttPasswordView MqttPassword() => new(false, false);

        public Task<SaveOutcome> SetMqttPasswordAsync(string? password, bool remove) => Task.FromResult(new SaveOutcome(true, "ok", []));

        public Task<ConnectionTestResult> TestMqttAsync(IReadOnlyDictionary<string, string> values, string? typedPassword) => Task.FromResult(new ConnectionTestResult(true, "ok"));

        public DongleEntriesView DongleEntries() => new(Existing, Existing.Count > 0);

        public Task<SaveOutcome> SaveDonglesAsync(IReadOnlyList<DongleEntry> entries)
        {
            SavedEntries = entries;
            return Task.FromResult(new SaveOutcome(true, "Saved. Restart to apply.", ["sniffer.dongle"]));
        }

        public string Save(JsonObject initial) => Save(initial, null);

        public string Save(JsonObject initial, string? dongle)
        {
            SavedInitial = (initial, dongle);
            return "saved";
        }
    }

    private StudioContext Register(ISnifferEngine engine, string dir, FakeConfig? config = null)
    {
        var context = new StudioContext(engine, new ActivityLog(), new StudioInfoView("http://127.0.0.1:8780/mcp", true, "x", dir, null), null, config,
            RefreshMs: NoRefreshMs, Configuration: config);
        Services.AddLocalization().AddSingleton(context);
        this.AddSettingsState();
        return context;
    }

    // Two BLE frames: one heard by d1 on channel 37, one by d2 on channel 38.
    private static async Task<MultiRig> RigWithFramesAsync()
    {
        var rig = await MultiRig.CreateAsync(3);
        await rig.StartBleAsync(37, 38, 39);
        rig.Air.EmitBle(1000, 37, -50, Lines.AdvIndTest);
        Assert.True(await rig.WaitHeardAsync(1));
        rig.Air.EmitBle(2000, 38, -60, Lines.AdvIndNoName);
        Assert.True(await rig.WaitHeardAsync(2));
        return rig;
    }

    [Fact]
    public async Task StatusBarShowsOneChipPerDongleInsteadOfTheSingleLinkChips()
    {
        await using var rig = await MultiRig.CreateAsync(3);
        Register(rig.Engine, rig.Dir);
        var cut = Render<StatusBar>();
        Assert.Equal(["d1", "d2", "d3"], cut.FindAll(".dongle-chip").Select(c => c.TextContent.Split(':')[0]));
        Assert.DoesNotContain("link:", cut.Markup);
        Assert.DoesNotContain("fw ", cut.Markup);
    }

    [Fact]
    public async Task StatusBarOfASingleDongleIsUnchanged()
    {
        await using var rig = await EngineRig.CreateAsync();
        Register(rig.Engine, rig.Dir);
        var cut = Render<StatusBar>();
        Assert.Empty(cut.FindAll(".dongle-chip"));
        Assert.Contains("link:", cut.Markup);
        Assert.Contains("fw", cut.Markup);
    }

    [Fact]
    public async Task NavigationOffersTheDonglesPageOnlyWithSeveralDongles()
    {
        await using var multi = await MultiRig.CreateAsync(2);
        Register(multi.Engine, multi.Dir);
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, "x"));
        Assert.Contains(cut.FindAll("nav a"), a => a.GetAttribute("href") == "dongles");

        await using var single = await EngineRig.CreateAsync();
        var other = new BunitContext();
        other.Services.AddLocalization().AddSingleton(new StudioContext(single.Engine, new ActivityLog(), new StudioInfoView(null, false, "x", single.Dir, null), null, null, RefreshMs: NoRefreshMs));
        other.JSInterop.Mode = JSRuntimeMode.Loose;
        var plain = other.Render<MainLayout>(p => p.Add(l => l.Body, "x"));
        Assert.DoesNotContain(plain.FindAll("nav a"), a => a.GetAttribute("href") == "dongles");
        other.Dispose();
    }

    [Fact]
    public async Task LiveShowsTheDongleColumnAndFiltersByDongle()
    {
        await using var rig = await RigWithFramesAsync();
        Register(rig.Engine, rig.Dir);
        var cut = Render<Live>();
        Assert.Contains(cut.FindAll("th"), h => h.TextContent == "dongle");
        Assert.Equal(["d2", "d1"], cut.FindAll("td.dongle").Select(c => c.TextContent)); // newest first
        Assert.DoesNotContain(cut.FindAll("select"), s => s.InnerHtml.Contains("XN297L")); // the mode moved to the Dongles page

        cut.Find("select[aria-label='dongle filter']").Change("d2");
        cut.FindAll("button").First(b => b.TextContent == "Apply").Click();
        Assert.Equal(["d2"], cut.FindAll("td.dongle").Select(c => c.TextContent));
    }

    [Fact]
    public async Task LiveOfASingleDongleHasNoDongleColumnOrFilter()
    {
        await using var rig = await EngineRig.CreateAsync();
        Register(rig.Engine, rig.Dir);
        var cut = Render<Live>();
        Assert.DoesNotContain(cut.FindAll("th"), h => h.TextContent == "dongle");
        Assert.Empty(cut.FindAll("select[aria-label='dongle filter']"));
        Assert.Contains(cut.FindAll("select"), s => s.InnerHtml.Contains("XN297L"));
    }

    [Fact]
    public async Task DonglesPageListsEveryDongleAndStopsOnlyTheOneClicked()
    {
        await using var rig = await RigWithFramesAsync();
        Register(rig.Engine, rig.Dir);
        var cut = Render<Dongles>();
        Assert.Equal(3, cut.FindAll("table[aria-label='dongles'] tbody tr").Count);
        cut.Find("tr[data-dongle='d2'] button:nth-of-type(2)").Click(); // Stop
        Func<string, bool> running = id => rig.Engine.Status(id)["running"]!.GetValue<bool>();
        cut.WaitForAssertion(() => Assert.False(running("d2")));
        Assert.True(running("d1"));
        Assert.True(running("d3"));
    }

    [Fact]
    public async Task SplitPresetAsksFirstThenGivesEachBleDongleOneAdvertisingChannel()
    {
        await using var rig = await MultiRig.CreateAsync(3);
        Register(rig.Engine, rig.Dir);
        var cut = Render<Dongles>();
        cut.FindAll("button").First(b => b.TextContent == "Split advertising channels").Click();
        cut.WaitForAssertion(() => Assert.Contains("will be set to channels 37, 38 and 39", cut.Markup));
        Assert.Equal("37,38,39", rig.Engine.Status("d2")["config"]!["adv_channels"]!.ToString()); // nothing changed before the confirmation
        await cut.FindAll("button").First(b => b.TextContent == "Apply").ClickAsync();
        cut.WaitForAssertion(() => Assert.Equal("39", rig.Engine.Status("d3")["config"]!["adv_channels"]!.ToString())); // the last one: all three are done
        Assert.Equal("37", rig.Engine.Status("d1")["config"]!["adv_channels"]!.ToString());
        Assert.Equal("38", rig.Engine.Status("d2")["config"]!["adv_channels"]!.ToString());
    }

    [Fact]
    public async Task DonglesPageOfASingleDongleSaysSo()
    {
        await using var rig = await EngineRig.CreateAsync();
        Register(rig.Engine, rig.Dir);
        var cut = Render<Dongles>();
        Assert.Contains("Only one dongle is configured", cut.Markup);
        Assert.Empty(cut.FindAll("table"));
    }

    [Fact]
    public async Task ConfigureAppliesToTheSelectedDongleOnly()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var config = new FakeConfig();
        Register(rig.Engine, rig.Dir, config);
        var cut = Render<Configure>();
        cut.Find("select[aria-label='dongle']").Change("d2");
        cut.FindAll("input").First(i => i.Parent!.TextContent.StartsWith("advertising channels")).Change("39");
        await cut.FindAll("button").First(b => b.TextContent == "Apply").ClickAsync();
        cut.WaitForAssertion(() => Assert.Equal("39", rig.Engine.Status("d2")["config"]!["adv_channels"]!.ToString()));
        Assert.Equal("39", rig.Engine.Status("d2")["config"]!["adv_channels"]!.ToString());
        Assert.NotEqual("39", rig.Engine.Status("d1")["config"]!["adv_channels"]!.ToString());

        await cut.FindAll("button").First(b => b.TextContent == "Save as startup configuration").ClickAsync();
        cut.WaitForAssertion(() => Assert.Equal("d2", config.SavedInitial!.Value.Dongle));
    }

    [Fact]
    public async Task SettingsCardAddsEntriesAndSavesThem()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var config = new FakeConfig();
        Register(rig.Engine, rig.Dir, config);
        var cut = Render<SettingsPage>(p => p.Add(x => x.Path, "dongles/list"));
        Assert.Single(cut.FindAll("[aria-label='dongle entries'] .dongle-entry"));
        Assert.Contains("ignored", cut.Markup); // the port setting is shadowed while entries exist
        cut.FindAll("button").First(b => b.TextContent == "Add").Click();
        cut.Find("input[aria-label='port of d2']").Change("COM9");
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.NotNull(config.SavedEntries));
        Assert.Equal(["d1", "d2"], config.SavedEntries!.Select(e => e.Id));
        Assert.Equal("COM9", config.SavedEntries![1].Port);
        Assert.Equal("AAA", config.SavedEntries![0].Serial);
        Assert.Contains("Restart to apply", cut.Markup);
    }

    [Fact]
    public async Task SettingsCardRemovesAnEntry()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var config = new FakeConfig();
        Register(rig.Engine, rig.Dir, config);
        var cut = Render<SettingsPage>(p => p.Add(x => x.Path, "dongles/list"));
        cut.Find("button[aria-label='Remove d1']").Click();
        Assert.Contains("Not saved yet", cut.Markup); // the removal is only pending until Save
        Assert.Null(config.SavedEntries);
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Empty(config.SavedEntries!));
        cut.WaitForAssertion(() => Assert.DoesNotContain("Not saved yet", cut.Markup));
    }

    /// <summary>
    /// After removing d1 and adding a new entry (which is d1 again) the text no longer says that d1 will be removed.
    /// </summary>
    [Fact]
    public async Task ReAddedEntryIsNoLongerAnnouncedAsRemoved()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        Register(rig.Engine, rig.Dir, new FakeConfig());
        var cut = Render<SettingsPage>(p => p.Add(x => x.Path, "dongles/list"));
        cut.Find("button[aria-label='Remove d1']").Click();
        Assert.Contains("d1 will be removed", cut.Markup);
        cut.FindAll("button").First(b => b.TextContent == "Add").Click();
        Assert.Contains("id=\"entry-d1\"", cut.Markup);
        Assert.DoesNotContain("will be removed", cut.Markup);
    }

    [Fact]
    public async Task SettingsCardOffersTheTrashButtonFirstInEveryEntry()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        Register(rig.Engine, rig.Dir, new FakeConfig());
        var cut = Render<DonglesCard>();
        var button = cut.Find(".dongle-entry .entry-head > :first-child");
        Assert.Equal("button", button.LocalName);
        Assert.Equal("Remove d1", button.GetAttribute("aria-label"));
        Assert.Equal("Remove d1", button.GetAttribute("title"));
        Assert.NotNull(button.QuerySelector("svg"));
    }

    [Fact]
    public async Task SettingsCardWarnsAboutAnEmptyEntryNextToOthers()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var config = new FakeConfig();
        Register(rig.Engine, rig.Dir, config);
        var cut = Render<SettingsPage>(p => p.Add(x => x.Path, "dongles/list"));
        Assert.DoesNotContain("neither a serial nor a port", cut.Markup); // a lone entry is fine
        cut.FindAll("button").First(b => b.TextContent == "Add").Click();
        Assert.Contains("neither a serial nor a port", cut.Find(".dongle-entry [role=note]").TextContent); // at the entry
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.NotNull(config.SavedEntries)); // a warning, not an error: it is saved
    }

    [Theory]
    [InlineData("COM8")]
    [InlineData("com12")]
    [InlineData("/dev/ttyACM0")]
    [InlineData(@"\\.\COM8")]
    public async Task SettingsCardRefusesAPortNameAsSerial(string typed)
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var config = new FakeConfig();
        Register(rig.Engine, rig.Dir, config);
        var cut = Render<SettingsPage>(p => p.Add(x => x.Path, "dongles/list"));
        cut.Find("input[aria-label='serial of d1']").Change(typed);
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("port field", cut.Find("#savebar-error").TextContent));
        Assert.Null(config.SavedEntries);
    }

    [Theory]
    [InlineData("AAA")]
    [InlineData("E0F1A2B3C4D5")]
    [InlineData("COMPLEX1")]
    [InlineData("C0M8")]
    public void SerialCheckKeepsRealSerialNumbers(string serial) => Assert.False(SettingsDraft.LooksLikePort(serial));

    [Fact]
    public void FilterModelPutsTheDongleIntoTheFilter()
    {
        var filter = new FilterModel { Dongle = "d2" }.Build();
        Assert.Equal("d2", filter["dongle"]!.ToString());
        Assert.Null(new FilterModel().Build()["dongle"]);
        Assert.Null(new FilterModel { Dongle = "d2" }.Validate(out _)); // the compiled filter accepts the key
    }

    [Fact]
    public async Task RecordingsOffersTheDongleAndTheFormatNoteOnlyWithSeveralDongles()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        Register(rig.Engine, rig.Dir);
        var cut = Render<Recordings>();
        Assert.Single(cut.FindAll("select[aria-label='record dongle']"));
        Assert.Contains("one interface per dongle", cut.Markup);
    }
}
