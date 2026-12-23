// The tree of the Settings page: addresses, what each node shows, ARIA markup, keyboard handling, expanded state, state dots.

using System.Text.Json.Nodes;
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

public sealed class SettingsTreeViewTests : BunitContext
{
    private async Task<IRenderedComponent<SettingsPage>> RenderAsync(string path = "", Func<JsonObject?>? mqtt = null)
    {
        var rig = await EngineRig.CreateAsync();
        this.AddStudio(rig.Engine, rig.Dir, new FakeSettingsAccess(), mqtt: mqtt);
        return Render<SettingsPage>(p => p.Add(x => x.Path, path));
    }

    private static string[] Keys(IRenderedComponent<SettingsPage> cut) => [.. cut.FindAll("[data-key]").Select(e => e.GetAttribute("data-key")!)];

    /// <summary>
    /// The empty address is the first node; an unknown address goes back to /settings.
    /// </summary>
    [Fact]
    public async Task EmptyPathIsGeneralAndAnUnknownPathGoesBack()
    {
        var cut = await RenderAsync();
        Assert.Equal("General", cut.Find("h2").TextContent.Replace("?", "").Trim());
        Assert.Equal("true", cut.Find("[data-path='general']").GetAttribute("aria-selected"));

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("settings/nowhere");
        cut.Render(p => p.Add(x => x.Path, "nowhere"));
        cut.WaitForAssertion(() => Assert.EndsWith("/settings", nav.Uri));
        Assert.Equal("true", cut.Find("[data-path='general']").GetAttribute("aria-selected"));
    }

    /// <summary>
    /// A parent shows exactly the settings of the leaves below it, a leaf only its own, and no setting is rendered twice.
    /// </summary>
    [Fact]
    public async Task EveryNodeShowsExactlyTheSettingsBelowIt()
    {
        var cut = await RenderAsync();
        foreach (var node in SettingsTree.All)
        {
            cut.Render(p => p.Add(x => x.Path, node.Path));
            var expected = SettingsTree.LeavesBelow(node).SelectMany(SettingsTree.FieldsOf).Select(f => f.Id).Order().ToArray();
            var shown = Keys(cut);
            Assert.Equal(expected, shown.Order().ToArray());
            Assert.Equal(shown.Length, shown.Distinct().Count());
            var headings = cut.FindAll(node.IsLeaf ? "h2" : "h3").Select(h => h.TextContent.Replace("?", "").Trim()).ToArray();
            Assert.Equal(SettingsTree.LeavesBelow(node).Select(l => l.Title), headings.Where(h => SettingsTree.LeavesBelow(node).Any(l => l.Title == h)));
        }
    }

    /// <summary>
    /// The markup is an ARIA tree: levels, set sizes, selected and expanded states, and exactly one item in the tab order.
    /// </summary>
    [Fact]
    public async Task TreeMarkupHasTheAriaRolesAndOneTabStop()
    {
        var cut = await RenderAsync("mqtt/broker");
        Assert.Equal("tree", cut.Find("ul.stree").GetAttribute("role"));
        Assert.Equal("Settings topics", cut.Find("ul.stree").GetAttribute("aria-label"));
        var mqtt = cut.Find("[data-path='mqtt']");
        Assert.Equal("treeitem", mqtt.GetAttribute("role"));
        Assert.Equal("1", mqtt.GetAttribute("aria-level"));
        Assert.Equal("5", mqtt.GetAttribute("aria-setsize"));
        Assert.Equal("5", mqtt.GetAttribute("aria-posinset"));
        Assert.Equal("true", mqtt.GetAttribute("aria-expanded")); // the parent of the selected leaf is open
        Assert.Equal("false", cut.Find("[data-path='dongles']").GetAttribute("aria-expanded"));
        var broker = cut.Find("[data-path='mqtt/broker']");
        Assert.Equal("2", broker.GetAttribute("aria-level"));
        Assert.Equal("true", broker.GetAttribute("aria-selected"));
        Assert.Null(broker.GetAttribute("aria-expanded")); // a leaf has none
        Assert.Equal("group", cut.Find("[data-path='mqtt'] > ul").GetAttribute("role"));
        Assert.Equal("0", broker.GetAttribute("tabindex"));
        Assert.Single(cut.FindAll("[role=treeitem][tabindex='0']"));
        Assert.Equal("settings/mqtt/broker", broker.QuerySelector("a")!.GetAttribute("href")); // a real link: opens in a new tab
    }

    private static Task Key(IRenderedComponent<SettingsPage> cut, string key) => cut.InvokeAsync(() => cut.FindComponent<SettingsTreeView>().Instance.OnKey(key));

    private static string Focus(IRenderedComponent<SettingsPage> cut) => cut.Find("[role=treeitem][tabindex='0']").GetAttribute("data-path")!;

    /// <summary>
    /// Down / Up walk through the visible items only (children of a closed parent are skipped); Home / End jump to the ends.
    /// </summary>
    [Fact]
    public async Task ArrowsMoveThroughTheVisibleItems()
    {
        var cut = await RenderAsync("general");
        Assert.Equal("general", Focus(cut));
        await Key(cut, "ArrowDown");
        Assert.Equal("general/appearance", Focus(cut));
        await Key(cut, "ArrowDown");
        await Key(cut, "ArrowDown");
        Assert.Equal("general/logging", Focus(cut));
        await Key(cut, "ArrowDown");
        Assert.Equal("dongles", Focus(cut)); // the closed parent comes next, its children are hidden
        await Key(cut, "ArrowDown");
        Assert.Equal("capture", Focus(cut));
        await Key(cut, "End");
        Assert.Equal("mqtt", Focus(cut));
        await Key(cut, "ArrowDown");
        Assert.Equal("mqtt", Focus(cut)); // stays at the end
        await Key(cut, "Home");
        Assert.Equal("general", Focus(cut));
        await Key(cut, "ArrowUp");
        Assert.Equal("general", Focus(cut));
    }

    /// <summary>
    /// Right opens a closed parent, then moves to its first child; Left on a leaf goes to the parent; Left on an open parent closes it.
    /// </summary>
    [Fact]
    public async Task RightAndLeftOpenCloseAndMoveToParentOrChild()
    {
        var cut = await RenderAsync("general");
        await Key(cut, "End");
        Assert.Equal("false", cut.Find("[data-path='mqtt']").GetAttribute("aria-expanded"));
        await Key(cut, "ArrowRight");
        Assert.Equal("true", cut.Find("[data-path='mqtt']").GetAttribute("aria-expanded"));
        Assert.Equal("mqtt", Focus(cut));
        await Key(cut, "ArrowRight");
        Assert.Equal("mqtt/broker", Focus(cut));
        await Key(cut, "ArrowLeft");
        Assert.Equal("mqtt", Focus(cut));
        await Key(cut, "ArrowLeft");
        Assert.Equal("false", cut.Find("[data-path='mqtt']").GetAttribute("aria-expanded"));
        Assert.Empty(cut.FindAll("[data-path='mqtt/broker']"));
        await Key(cut, "ArrowRight");
        await Key(cut, "ArrowDown");
        await Key(cut, "ArrowLeft"); // a leaf: to the parent, which stays open
        Assert.Equal("mqtt", Focus(cut));
        Assert.Equal("true", cut.Find("[data-path='mqtt']").GetAttribute("aria-expanded"));
    }

    /// <summary>
    /// Enter and Space open the focused node (navigation), the others only move the focus.
    /// </summary>
    [Fact]
    public async Task EnterSelectsTheFocusedNode()
    {
        var cut = await RenderAsync("general");
        var nav = Services.GetRequiredService<NavigationManager>();
        await Key(cut, "End");
        await Key(cut, "Enter");
        cut.WaitForAssertion(() => Assert.EndsWith("/settings/mqtt", nav.Uri));
        await Key(cut, "Home");
        await Key(cut, " ");
        cut.WaitForAssertion(() => Assert.EndsWith("/settings/general", nav.Uri));
    }

    /// <summary>
    /// What was opened stays open when the user goes to another node and comes back.
    /// </summary>
    [Fact]
    public async Task ExpandedStateIsKeptAcrossNodes()
    {
        var cut = await RenderAsync("mqtt");
        cut.Render(p => p.Add(x => x.Path, "capture/buffer"));
        Assert.Equal("true", cut.Find("[data-path='capture']").GetAttribute("aria-expanded"));
        Assert.Equal("true", cut.Find("[data-path='mqtt']").GetAttribute("aria-expanded")); // still open
        await cut.Find("[data-path='mqtt'] > .row button.twisty").ClickAsync();
        cut.WaitForAssertion(() => Assert.Equal("false", cut.Find("[data-path='mqtt']").GetAttribute("aria-expanded")));
    }

    /// <summary>
    /// Dots: dongles and MQTT carry one, with text and tooltip; a parent shows the worst of its leaves; other nodes have none.
    /// </summary>
    [Fact]
    public async Task DotsCarryTextAndRollUp()
    {
        var cut = await RenderAsync("general", mqtt: () => new JsonObject { ["connected"] = false, ["last_error"] = "refused" });
        var broker = cut.Find("[data-path='mqtt']").QuerySelector(".dot")!;
        Assert.Contains("bad", broker.ClassList);
        Assert.Contains("MQTT: not connected", broker.GetAttribute("title"));
        Assert.Contains("refused", broker.QuerySelector(".sr-only")!.TextContent); // visually hidden text for screen readers
        Assert.Empty(cut.Find("[data-path='capture']").QuerySelectorAll(":scope > .row .dot"));
        Assert.NotEmpty(cut.Find("[data-path='dongles']").QuerySelectorAll(":scope > .row .dot")); // rolled up from the dongle list
    }

    /// <summary>
    /// Changes show as a number at their node and add up at the parents.
    /// </summary>
    [Fact]
    public async Task ChangesAreCountedAtTheNodes()
    {
        var cut = await RenderAsync("mqtt/broker");
        cut.Find("#f-mqtt\\.host").Change("x");
        Assert.Equal("1", cut.Find("[data-path='mqtt/broker'] .count.changes").TextContent);
        Assert.Equal("1", cut.Find("[data-path='mqtt'] > .row .count.changes").TextContent);
        Assert.Empty(cut.Find("[data-path='general']").QuerySelectorAll(":scope > .row .count"));
    }
}

public sealed class SettingsHealthTests
{
    private static JsonObject Status(params string[] links) =>
        links.Length == 1 ? new JsonObject { ["link"] = links[0] } : new JsonObject { ["dongles"] = new JsonArray(links.Select(l => (JsonNode)new JsonObject { ["link"] = l }).ToArray()) };

    /// <summary>
    /// Dongles: all connected = ok, some or released = warn, none = bad; switched-off dongles do not count.
    /// </summary>
    [Theory]
    [InlineData(HealthLevel.Ok, "connected")]
    [InlineData(HealthLevel.Bad, "disconnected")]
    [InlineData(HealthLevel.Warn, "released")]
    [InlineData(HealthLevel.Ok, "connected", "connected")]
    [InlineData(HealthLevel.Warn, "connected", "disconnected")]
    [InlineData(HealthLevel.Bad, "disconnected", "disconnected")]
    [InlineData(HealthLevel.Ok, "connected", "disabled")]
    public void DongleLevels(HealthLevel level, params string[] links) => Assert.Equal(level, SettingsHealth.Of(HealthSource.Dongles, Status(links), null)!.Level);

    /// <summary>
    /// MQTT: null = off, connected = ok, else bad with the last error (shortened).
    /// </summary>
    [Fact]
    public void MqttLevels()
    {
        Assert.Equal(HealthLevel.Off, SettingsHealth.Of(HealthSource.Mqtt, null, null)!.Level);
        Assert.Equal(HealthLevel.Ok, SettingsHealth.Of(HealthSource.Mqtt, null, new JsonObject { ["connected"] = true })!.Level);
        var bad = SettingsHealth.Of(HealthSource.Mqtt, null, new JsonObject { ["connected"] = false, ["last_error"] = new string('x', 500) })!;
        Assert.Equal(HealthLevel.Bad, bad.Level);
        Assert.True(bad.Text.Length < 200);
        Assert.Null(SettingsHealth.Of(HealthSource.None, null, null));
    }

    /// <summary>
    /// Roll-up: bad beats warn beats ok beats off; nothing in = nothing out.
    /// </summary>
    [Fact]
    public void WorstOfSeveral()
    {
        SettingsHealthMark Mark(HealthLevel l) => new(l, l.ToString());
        Assert.Equal(HealthLevel.Bad, SettingsHealth.Worst([Mark(HealthLevel.Ok), null, Mark(HealthLevel.Bad), Mark(HealthLevel.Warn)])!.Level);
        Assert.Equal(HealthLevel.Ok, SettingsHealth.Worst([Mark(HealthLevel.Off), Mark(HealthLevel.Ok)])!.Level);
        Assert.Null(SettingsHealth.Worst([null, null]));
    }
}
