// Search over the settings: the pure search, the highlight, and the search UI of the page.

using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using BleSnifferStudio.UI.Pages;
using BleSnifferStudio.UI.SettingsPanel;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests.SettingsPanel;

public sealed class SettingsSearchTests
{
    private static string Default(SettingField f) => SettingsSearch.DefaultText(f);

    private static SearchResult Find(string query, bool onlyChanged = false, Func<SettingField, string>? value = null) => SettingsSearch.Run(query, onlyChanged, value ?? Default);

    private static string[] Fields(SearchResult r) => [.. r.Hits.Where(h => h.FieldId is not null).Select(h => h.FieldId!)];

    /// <summary>
    /// A word finds a setting by its key, label and explanation, case-insensitively.
    /// </summary>
    [Fact]
    public void FindsByKeyLabelAndHelp()
    {
        Assert.Contains("mqtt.port", Fields(Find("mqtt.port")));
        Assert.Equal(["mqtt.port"], Fields(Find("mqtt.port")));
        Assert.Contains("mqtt.host", Fields(Find("BROKER HOST")));
        Assert.Contains("sniffer.buffer_frames", Fields(Find("ring buffer"))); // a word of the explanation
    }

    /// <summary>
    /// Every word must match (AND), in any order.
    /// </summary>
    [Fact]
    public void AllWordsMustOccur()
    {
        Assert.Contains("mqtt.port", Fields(Find("port broker")));
        Assert.Empty(Fields(Find("port zzzzqq")));
    }

    /// <summary>
    /// The topic names are searchable: "MQTT" finds the settings below the MQTT node, "Home Assistant" those of that leaf.
    /// </summary>
    [Fact]
    public void TopicNamesAreSearchable()
    {
        Assert.All(SettingsCatalog.Fields.Where(f => f.Topic.StartsWith("mqtt/", StringComparison.Ordinal)), f => Assert.Contains(f.Id, Fields(Find("mqtt"))));
        Assert.Contains("mqtt.ha_control", Fields(Find("home assistant")));
    }

    /// <summary>
    /// The current value is searched; a changed value finds the setting.
    /// </summary>
    [Fact]
    public void FindsByCurrentValue()
    {
        var result = Find("broker.example", value: f => f.Id == "mqtt.host" ? "broker.example" : Default(f));
        Assert.Equal(["mqtt.host"], Fields(result));
    }

    /// <summary>
    /// Settings under Advanced are found like the others.
    /// </summary>
    [Fact]
    public void FindsAdvancedSettings()
    {
        var hit = Find("queue size");
        Assert.Contains("mqtt.queue_size", Fields(hit));
        Assert.True(SettingsCatalog.Fields.Single(f => f.Id == "mqtt.queue_size").Advanced);
    }

    /// <summary>
    /// Secrets are never searched: the value reader is only asked for catalog settings, and a password or token word finds only fixed block words.
    /// </summary>
    [Fact]
    public void SecretsAreNeverIndexed()
    {
        var asked = new HashSet<string>();
        var result = Find("password", value: f =>
        {
            asked.Add(f.Id);
            return Default(f);
        });
        Assert.All(asked, id => Assert.Contains(SettingsCatalog.Fields, f => f.Id == id));
        Assert.DoesNotContain("mqtt.password", asked);
        Assert.Empty(Fields(result)); // no setting is called password
        Assert.Equal(SpecialCard.MqttPassword, Assert.Single(result.Hits).Card); // the block is found by its fixed words
        Assert.Equal(SettingsCatalog.Fields.Select(f => f.Id).Distinct().Count(), SettingsCatalog.Fields.Count);
    }

    /// <summary>
    /// Special blocks are found by their registered words and shown whole.
    /// </summary>
    [Theory]
    [InlineData("firewall", SpecialCard.Lan)]
    [InlineData("uf2", SpecialCard.FirmwareUpdate)]
    [InlineData("dark", SpecialCard.Appearance)]
    [InlineData("regenerate", SpecialCard.Token)]
    [InlineData("trash", SpecialCard.DongleList)]
    [InlineData("explorer", SpecialCard.Files)]
    public void FindsSpecialBlocks(string word, SpecialCard card) => Assert.Contains(Find(word).Hits, h => h.Card == card);

    /// <summary>
    /// "Only changed from default": a value that differs is kept, one that equals the default is not; with a query both must hold.
    /// </summary>
    [Fact]
    public void OnlyChangedFiltersByTheDefault()
    {
        string Edited(SettingField f) => f.Id is "mqtt.host" or "log.level" ? "other" : Default(f);
        Assert.Equal(["log.level", "mqtt.host"], Fields(Find("", true, Edited)).Order());
        Assert.Equal(["mqtt.host"], Fields(Find("mqtt", true, Edited)));
        Assert.Empty(Fields(Find("", true)));
        Assert.DoesNotContain(SettingsSearch.Run("", true, Default).Hits, h => h.Card is not null); // blocks only with entries
        Assert.Contains(SettingsSearch.Run("", true, Default, hasDongleEntries: true).Hits, h => h.Card == SpecialCard.DongleList);
    }

    /// <summary>
    /// Counts per node include the parents; For() returns the filter of a leaf.
    /// </summary>
    [Fact]
    public void CountsRollUpToTheParents()
    {
        var result = Find("mqtt.port");
        Assert.Equal(1, result.CountsByNode["mqtt/broker"]);
        Assert.Equal(1, result.CountsByNode["mqtt"]);
        Assert.False(result.CountsByNode.ContainsKey("general"));
        Assert.NotNull(result.For(SettingsTree.Find("mqtt/broker")!));
        Assert.Null(result.For(SettingsTree.Find("general/files")!));
        Assert.Equal((1, 1), (result.Count, result.TopicCount));
    }

    /// <summary>
    /// The highlight cuts at the hits, merges overlaps, ignores case and keeps HTML characters as plain text.
    /// </summary>
    [Fact]
    public void HighlightSplitsIntoSegments()
    {
        var parts = Highlight.Split("Broker host and Host name", ["host"]);
        Assert.Equal(["Broker ", "host", " and ", "Host", " name"], parts.Select(p => p.Text));
        Assert.Equal([false, true, false, true, false], parts.Select(p => p.IsMatch));
        Assert.Equal(["abcd"], Highlight.Split("abcd", ["ab", "bc", "cd"]).Select(p => p.Text)); // merged
        Assert.True(Highlight.Split("abcd", ["ab", "bc", "cd"]).Single().IsMatch);
        Assert.Equal("<b>", Highlight.Split("a <b> c", ["<b>"])[1].Text);
        Assert.Equal(["nothing"], Highlight.Split("nothing", []).Select(p => p.Text));
        Assert.Equal([""], Highlight.Split("", ["x"]).Select(p => p.Text));
    }
}

public sealed class SettingsSearchUiTests : BunitContext
{
    private async Task<(IRenderedComponent<SettingsPage> Cut, FakeSettingsAccess Fake)> RenderAsync(string path = "")
    {
        var rig = await EngineRig.CreateAsync();
        var fake = new FakeSettingsAccess();
        this.AddStudio(rig.Engine, rig.Dir, fake);
        return (Render<SettingsPage>(p => p.Add(x => x.Path, path)), fake);
    }

    private static async Task Type(IRenderedComponent<SettingsPage> cut, string text) => await cut.Find("#settings-search").InputAsync(text);

    // The tests have no router: after the page navigated, pass the new address to it the way the router would.
    private void Follow(IRenderedComponent<SettingsPage> cut)
    {
        var uri = Services.GetRequiredService<NavigationManager>().Uri;
        var path = uri[(uri.IndexOf("/settings", StringComparison.Ordinal) + "/settings".Length)..].Trim('/');
        cut.Render(p => p.Add(x => x.Path, path));
    }

    /// <summary>
    /// Markup of a hit shows the match in a mark element; HTML typed into the search stays text.
    /// </summary>
    [Fact]
    public void MarkedTextEncodesHtml()
    {
        Services.AddLocalization();
        var cut = Render<Marked>(p => p.Add(x => x.Text, "use <b>bold</b> port").Add(x => x.Terms, ["<b>", "port"]));
        Assert.Empty(cut.FindAll("b"));
        Assert.Equal(["&lt;b&gt;", "port"], cut.FindAll("mark").Select(m => m.InnerHtml));
    }

    /// <summary>
    /// Typing filters after a pause: the tree shows only nodes with hits (with counts), the count text appears, the matching rows are highlighted.
    /// </summary>
    [Fact]
    public async Task TypingFiltersTreeAndContent()
    {
        var (cut, _) = await RenderAsync("general");
        await Type(cut, "mqtt.port");
        cut.WaitForAssertion(() => Assert.Equal("1 setting found in 1 topic", cut.Find("#search-count").TextContent));
        Assert.Empty(cut.FindAll("[data-path='general']")); // no hit under General
        Assert.Equal("1", cut.Find("[data-path='mqtt/broker'] .count.hits").TextContent);
        Assert.Empty(cut.FindAll("[aria-selected='true']")); // no topic picked: the right side lists all hits
        Assert.Equal(["mqtt.port"], cut.FindAll("[data-key]").Select(e => e.GetAttribute("data-key")));
    }

    /// <summary>
    /// A hit under Advanced is shown as a normal row, not hidden in the collapsed area; the key is highlighted.
    /// </summary>
    [Fact]
    public async Task AdvancedHitIsShownOpen()
    {
        var (cut, _) = await RenderAsync("mqtt");
        await Type(cut, "queue_size");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-key='mqtt.queue_size']")));
        var row = cut.Find("[data-key='mqtt.queue_size']");
        Assert.NotEqual("DETAILS", row.ParentElement!.TagName);
        Assert.NotEmpty(row.QuerySelectorAll("mark"));
        Assert.Single(cut.FindAll("[data-key]")); // only the match
    }

    /// <summary>
    /// No hit: the text says so and offers to clear.
    /// </summary>
    [Fact]
    public async Task NoHitSaysSoAndClearRestores()
    {
        var (cut, _) = await RenderAsync("capture/buffer");
        await Type(cut, "zzzzqq");
        cut.WaitForAssertion(() => Assert.Equal("No settings found.", cut.Find("#search-none").TextContent));
        Assert.Empty(cut.FindAll("[data-key]"));
        await cut.Find("#search-clear-all").ClickAsync();
        Assert.Empty(cut.FindAll("#search-none"));
        Assert.Empty(cut.FindAll("#search-count"));
        Assert.NotEmpty(cut.FindAll("[data-path='general']")); // the whole tree is back
    }

    /// <summary>
    /// Esc ends the search and goes back to the node that was open before (the address changes to it).
    /// </summary>
    [Fact]
    public async Task EscapeRestoresTheEarlierNode()
    {
        var (cut, _) = await RenderAsync("capture/buffer");
        var nav = Services.GetRequiredService<NavigationManager>();
        await Type(cut, "mqtt.port");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#search-count")));
        Assert.Empty(cut.FindAll("[aria-selected='true']")); // all hits are listed, no topic is selected
        await cut.Find("#settings-search").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#search-count")));
        Assert.Equal("true", cut.Find("[data-path='capture/buffer']").GetAttribute("aria-selected")); // the earlier node is shown again
        var again = cut.Find("#settings-search-clear");
        Assert.True(again.HasAttribute("disabled"));
    }

    /// <summary>
    /// Until a topic is picked, the right side shows every hit of every topic, each under its own heading; picking a topic narrows it
    /// to that topic, and a new query shows all hits again.
    /// </summary>
    [Fact]
    public async Task SearchShowsAllHitsUntilATopicIsPicked()
    {
        var (cut, _) = await RenderAsync("general");
        await Type(cut, "mqtt");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#search-count")));
        var count = int.Parse(cut.Find("#search-count").TextContent.Split(' ')[0]);
        var keys = cut.FindAll("[data-key]").Select(e => e.GetAttribute("data-key")).ToList();
        Assert.Equal(count, keys.Count + cut.FindAll("#mqtt-password-row").Count); // every hit is listed once (blocks count too)
        Assert.True(keys.Any(k => k!.StartsWith("mqtt.", StringComparison.Ordinal)) && keys.Any(k => k!.StartsWith("dissect.", StringComparison.Ordinal))); // several topics
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.NotEmpty(cut.FindAll("#search-results-title"));

        await cut.Find("[data-path='mqtt/home-assistant'] a").ClickAsync();
        Assert.All(cut.FindAll("[data-key]"), e => Assert.StartsWith("mqtt.ha_", e.GetAttribute("data-key")));
        await Type(cut, "mqtts");
        await Type(cut, "mqtt");
        cut.WaitForAssertion(() => Assert.Equal(keys.Count, cut.FindAll("[data-key]").Count));
    }

    /// <summary>
    /// "Only changed from default" lists the edited settings.
    /// </summary>
    [Fact]
    public async Task OnlyChangedListsTheEditedSettings()
    {
        var (cut, _) = await RenderAsync("mqtt/broker");
        cut.Find("#f-mqtt\\.host").Change("broker.example");
        await cut.Find("#settings-only-changed").ChangeAsync(true);
        cut.WaitForAssertion(() => Assert.Equal("1 setting found in 1 topic", cut.Find("#search-count").TextContent));
        Assert.Equal(["mqtt.host"], cut.FindAll("[data-key]").Select(e => e.GetAttribute("data-key")));
    }

    /// <summary>
    /// A changed setting that the filter hides is counted in the bar; edits made while filtering are real edits.
    /// </summary>
    [Fact]
    public async Task HiddenChangesAreCountedInTheBar()
    {
        var (cut, _) = await RenderAsync("mqtt/broker");
        cut.Find("#f-mqtt\\.host").Change("broker.example");
        await Type(cut, "keep-alive");
        cut.WaitForAssertion(() => Assert.Equal("1 setting found in 1 topic", cut.Find("#search-count").TextContent));
        Assert.Contains("1 outside the current filter", cut.Find("#savebar").TextContent);
        cut.Find("#f-mqtt\\.keepalive").Change("45");
        Assert.Equal("2 changes", cut.Find("#savebar-count").TextContent);
    }

    /// <summary>
    /// A refused save clears the filter so that the faulty setting is visible, and says so.
    /// </summary>
    [Fact]
    public async Task RefusedSaveClearsTheFilter()
    {
        var (cut, fake) = await RenderAsync("mqtt");
        cut.Find("#f-mqtt\\.keepalive").Change("abc");
        await Type(cut, "broker host");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#search-count")));
        fake.Next = new SaveOutcome(false, "[mqtt] keepalive: expected a whole number", [], "mqtt.keepalive");
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("filter was cleared", cut.Find("#savebar-error").TextContent));
        Assert.Empty(cut.FindAll("#search-count"));
        Assert.NotEmpty(cut.FindAll("[data-key='mqtt.keepalive']"));
    }
}
