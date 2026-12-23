// The tree of settings topics: the single place that knows titles, structure, help topics and which content belongs to which leaf.
//
// The catalog (Core) only names the leaf of every field (SettingField.Topic); special content that is not a plain field
// (the theme choice, the dongle list, ...) is assigned here. Coverage tests fail when a field or a special block is
// in no leaf or in two.

using BleSnifferStudio.Config;

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// Content of the Settings page that is not a plain catalog field. Each value belongs to exactly one leaf.
/// </summary>
public enum SpecialCard
{
    /// <summary>Colour scheme choice (browser or window local).</summary>
    Appearance,

    /// <summary>Config file, data directory and the other files, with their path buttons.</summary>
    Files,

    /// <summary>The access token: show, copy, regenerate, login link.</summary>
    Token,

    /// <summary>The <c>[[sniffer.dongle]]</c> entries.</summary>
    DongleList,

    /// <summary>Firmware check, download and flashing.</summary>
    FirmwareUpdate,

    /// <summary>LAN access helper (a block inside the leaf of the bind address).</summary>
    Lan,

    /// <summary>MQTT password and the connection test (a block inside the broker leaf).</summary>
    MqttPassword,
}

/// <summary>
/// Which live state a node shows as a coloured dot.
/// </summary>
public enum HealthSource
{
    /// <summary>No dot.</summary>
    None,

    /// <summary>The dongle links.</summary>
    Dongles,

    /// <summary>The MQTT connection.</summary>
    Mqtt,
}

/// <summary>
/// One node of the settings tree. A node without children is a leaf and owns settings; a parent shows the settings of all leaves below it.
/// </summary>
/// <param name="Path">The route below <c>/settings</c> (<c>mqtt/broker</c>); single lowercase words, <c>-</c> inside.</param>
/// <param name="Title">Caption in the tree and in the heading.</param>
/// <param name="HelpTopic">Help topic the "?" of the heading opens.</param>
/// <param name="Children">Sub nodes in display order (empty for a leaf).</param>
/// <param name="Cards">Special content owned by this leaf.</param>
/// <param name="Health">Live state shown at the node (leaves only; a parent shows the worst of its leaves).</param>
public sealed record SettingsNode(string Path, string Title, string HelpTopic, IReadOnlyList<SettingsNode> Children, IReadOnlyList<SpecialCard> Cards, HealthSource Health)
{
    /// <summary>
    /// True when the node has no sub nodes.
    /// </summary>
    public bool IsLeaf => Children.Count == 0;

    /// <summary>
    /// Nesting depth: 1 for the top nodes, 2 for their children.
    /// </summary>
    public int Level => Path.Count(c => c == '/') + 1;
}

/// <summary>
/// The tree and its lookups.
/// </summary>
public static class SettingsTree
{
    private static SettingsNode Leaf(string path, string title, string help, HealthSource health, params SpecialCard[] cards) =>
        new(path, title, help, [], cards, health);

    private static SettingsNode Branch(string path, string title, string help, params SettingsNode[] children) =>
        new(path, title, help, children, [], HealthSource.None);

    /// <summary>
    /// The five top nodes in display order.
    /// </summary>
    public static IReadOnlyList<SettingsNode> Roots { get; } =
    [
        Branch("general", "General", "settings/general",
            Leaf("general/appearance", "Appearance", "settings/appearance", HealthSource.None, SpecialCard.Appearance),
            Leaf("general/files", "Files", "settings/general", HealthSource.None, SpecialCard.Files),
            Leaf("general/logging", "Logging", "settings/logging", HealthSource.None)),
        Branch("dongles", "Dongles", "settings/dongles",
            Leaf("dongles/connection", "Connection", "settings/dongles", HealthSource.None),
            Leaf("dongles/list", "Dongle list", "settings/dongles", HealthSource.Dongles, SpecialCard.DongleList),
            Leaf("dongles/firmware", "Firmware", "settings/firmware", HealthSource.None, SpecialCard.FirmwareUpdate)),
        Branch("capture", "Capture", "settings/capture",
            Leaf("capture/recording", "Recording", "settings/capture", HealthSource.None),
            Leaf("capture/buffer", "Buffer and duplicates", "settings/capture", HealthSource.None),
            Leaf("capture/dissection", "Protocol dissection", "settings/dissection", HealthSource.None)),
        Branch("access", "Access", "settings/listener",
            Leaf("access/token", "Token", "settings/token", HealthSource.None, SpecialCard.Token),
            Leaf("access/mcp", "MCP server", "settings/listener", HealthSource.None),
            Leaf("access/web", "Web UI and LAN", "settings/listener", HealthSource.None, SpecialCard.Lan)),
        Branch("mqtt", "MQTT", "settings/mqtt",
            Leaf("mqtt/broker", "Broker", "settings/mqtt", HealthSource.Mqtt, SpecialCard.MqttPassword),
            Leaf("mqtt/topics", "Topics and limits", "settings/mqtt", HealthSource.None),
            Leaf("mqtt/home-assistant", "Home Assistant", "settings/home-assistant", HealthSource.None)),
    ];

    /// <summary>
    /// Every node (parents before their children), in display order.
    /// </summary>
    public static IReadOnlyList<SettingsNode> All { get; } = [.. Roots.SelectMany(r => new[] { r }.Concat(r.Children))];

    /// <summary>
    /// The leaves in display order.
    /// </summary>
    public static IReadOnlyList<SettingsNode> Leaves { get; } = [.. All.Where(n => n.IsLeaf)];

    /// <summary>
    /// The node of the first (default) address, <c>general</c>.
    /// </summary>
    public static SettingsNode Default => Roots[0];

    /// <summary>
    /// Finds a node by its path (case-insensitive, slashes at the ends ignored); null when there is none.
    /// </summary>
    public static SettingsNode? Find(string? path)
    {
        var key = (path ?? "").Trim('/');
        return All.FirstOrDefault(n => string.Equals(n.Path, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The leaves shown when <paramref name="node"/> is selected: the node itself for a leaf, else every leaf below it (tree order).
    /// </summary>
    public static IReadOnlyList<SettingsNode> LeavesBelow(SettingsNode node) => node.IsLeaf ? [node] : node.Children;

    /// <summary>
    /// The parent of a node, null for a top node.
    /// </summary>
    public static SettingsNode? Parent(SettingsNode node) => node.Level == 1 ? null : Find(node.Path[..node.Path.IndexOf('/')]);

    /// <summary>
    /// The leaf that owns a catalog field; null for an id that is not in the catalog or names no leaf.
    /// </summary>
    public static SettingsNode? NodeOfField(string fieldId) =>
        SettingsCatalog.Fields.FirstOrDefault(f => f.Id == fieldId) is { } field ? Find(field.Topic) : null;

    /// <summary>
    /// The leaf that owns a special block.
    /// </summary>
    public static SettingsNode NodeOfSpecial(SpecialCard card) => Leaves.Single(l => l.Cards.Contains(card));

    /// <summary>
    /// The catalog fields of a leaf in catalog order (empty for a parent).
    /// </summary>
    public static IEnumerable<SettingField> FieldsOf(SettingsNode leaf) => SettingsCatalog.Fields.Where(f => f.Topic == leaf.Path);
}
