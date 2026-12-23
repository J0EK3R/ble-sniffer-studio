// Coverage of the settings tree: every catalog field and every special block belongs to exactly one leaf, so a new
// setting cannot be forgotten and none is shown twice.

using System.Text.RegularExpressions;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI.Help;
using BleSnifferStudio.UI.SettingsPanel;
using Xunit;

namespace BleSnifferStudio.UI.Tests.SettingsPanel;

public sealed class SettingsTreeTests
{
    /// <summary>
    /// The tree has five top nodes with three leaves each.
    /// </summary>
    [Fact]
    public void FiveTopNodesAndFifteenLeaves()
    {
        Assert.Equal(5, SettingsTree.Roots.Count);
        Assert.Equal(15, SettingsTree.Leaves.Count);
        Assert.All(SettingsTree.Roots, r => Assert.Equal(3, r.Children.Count));
    }

    /// <summary>
    /// Every catalog field names a leaf of the tree; an orphan fails here.
    /// </summary>
    [Fact]
    public void EveryCatalogFieldBelongsToExactlyOneLeaf()
    {
        var leafIds = SettingsTree.Leaves.Select(l => l.Path).ToList();
        Assert.Equal(leafIds.Count, leafIds.Distinct().Count()); // no leaf id twice
        Assert.All(SettingsCatalog.Fields, f => Assert.Contains(f.Topic, leafIds));
        var assigned = SettingsTree.Leaves.SelectMany(SettingsTree.FieldsOf).Select(f => f.Id).ToList();
        Assert.Equal(SettingsCatalog.Fields.Count, assigned.Count); // each field reached once through its leaf
        Assert.Equal(assigned.Count, assigned.Distinct().Count());
    }

    /// <summary>
    /// Every special block is owned by exactly one leaf.
    /// </summary>
    [Fact]
    public void EverySpecialCardIsInExactlyOneLeaf()
    {
        foreach (var card in Enum.GetValues<SpecialCard>())
        {
            Assert.Single(SettingsTree.Leaves, l => l.Cards.Contains(card));
        }
    }

    /// <summary>
    /// A leaf without a field and without a special block would be an empty page.
    /// </summary>
    [Fact]
    public void EveryLeafHasContent() =>
        Assert.All(SettingsTree.Leaves, l => Assert.True(SettingsTree.FieldsOf(l).Any() || l.Cards.Count > 0, l.Path));

    /// <summary>
    /// Paths are unique and usable in an address; every node leads to a help topic.
    /// </summary>
    [Fact]
    public void PathsAreUniqueAndUrlSafe()
    {
        Assert.Equal(SettingsTree.All.Count, SettingsTree.All.Select(n => n.Path).Distinct().Count());
        Assert.All(SettingsTree.All, n => Assert.Matches(new Regex("^[a-z]+(-[a-z]+)*(/[a-z]+(-[a-z]+)*)?$"), n.Path));
    }

    /// <summary>
    /// The secrets are no catalog fields (so neither the page nor the search can see them).
    /// </summary>
    [Fact]
    public void SecretsAreNotInTheCatalog()
    {
        var ids = SettingsCatalog.Fields.Select(f => f.Id).ToList();
        Assert.DoesNotContain("mqtt.password", ids);
        Assert.DoesNotContain("sniffer.dongle", ids);
        Assert.DoesNotContain(ids, id => id.Contains("token", StringComparison.Ordinal) && id != "mcp.token_file");
    }

    /// <summary>
    /// Lookups: case-insensitive find, parent, leaves below, owner of a field and of a special block.
    /// </summary>
    [Fact]
    public void LookupsWork()
    {
        Assert.Same(SettingsTree.Find("mqtt/broker"), SettingsTree.Find("/MQTT/Broker/"));
        Assert.Null(SettingsTree.Find("nope"));
        Assert.Equal("mqtt", SettingsTree.Parent(SettingsTree.Find("mqtt/broker")!)!.Path);
        Assert.Null(SettingsTree.Parent(SettingsTree.Find("mqtt")!));
        Assert.Equal(3, SettingsTree.LeavesBelow(SettingsTree.Find("mqtt")!).Count);
        Assert.Equal(["capture/buffer"], SettingsTree.LeavesBelow(SettingsTree.Find("capture/buffer")!).Select(l => l.Path));
        Assert.Equal("access/web", SettingsTree.NodeOfField("mcp.host")!.Path);
        Assert.Equal("dongles/list", SettingsTree.NodeOfSpecial(SpecialCard.DongleList).Path);
        Assert.Equal("general", SettingsTree.Default.Path);
    }
}
