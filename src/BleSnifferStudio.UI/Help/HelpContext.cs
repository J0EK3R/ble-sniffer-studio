// Which help topic belongs to which page and which card of the Settings page. One table for the layout icon, the card
// links and the tests.

using BleSnifferStudio.Config;

namespace BleSnifferStudio.UI.Help;

/// <summary>
/// Maps pages and Settings cards to their help topic.
/// </summary>
internal static class HelpContext
{
    /// <summary>
    /// Caption of the Settings cards that are not a settings group of the catalog.
    /// </summary>
    public const string CardToken = "Access token";

    /// <summary>
    /// Caption of the appearance card.
    /// </summary>
    public const string CardAppearance = "Appearance";

    /// <summary>
    /// Caption of the files card.
    /// </summary>
    public const string CardFiles = "Files";

    /// <summary>
    /// Caption of the dongles card.
    /// </summary>
    public const string CardDongles = "Dongles";

    /// <summary>
    /// Caption of the firmware card.
    /// </summary>
    public const string CardFirmware = "Firmware";

    /// <summary>Caption of the card groups of the interim page (replaced by the tree nodes in a later step).</summary>
    public const string GroupListener = "MCP and web listener", GroupDongle = "Dongle and capture", GroupMqtt = "MQTT", GroupHomeAssistant = "Home Assistant",
        GroupDissect = "Protocol dissection", GroupFirmware = "Firmware updates", GroupLog = "Logging";

    // base relative path of a page -> topic
    private static readonly Dictionary<string, string> Pages = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = "pages/live",
        ["dongles"] = "pages/dongles",
        ["devices"] = "pages/devices",
        ["connections"] = "pages/connections",
        ["configure"] = "pages/configure",
        ["recordings"] = "pages/recordings",
        ["status"] = "pages/status",
        ["settings"] = "pages/settings",
    };

    // caption of a Settings card -> topic
    private static readonly Dictionary<string, string> Cards = new(StringComparer.Ordinal)
    {
        [CardToken] = "settings/token",
        [CardAppearance] = "settings/appearance",
        [CardFiles] = "pages/settings",
        [CardDongles] = "settings/dongles",
        [GroupListener] = "settings/listener",
        [GroupDongle] = "settings/dongle",
        [GroupMqtt] = "settings/mqtt",
        [GroupHomeAssistant] = "settings/home-assistant",
        [GroupDissect] = "settings/dissection",
        [CardFirmware] = "settings/firmware",
        [GroupFirmware] = "settings/firmware",
        [GroupLog] = "settings/logging",
    };

    /// <summary>
    /// The page paths that have a topic (without the help itself).
    /// </summary>
    public static IReadOnlyCollection<string> PagePaths => Pages.Keys;

    /// <summary>
    /// The topic of a page. The argument is the path relative to the base address of the application (as given by
    /// <c>NavigationManager.ToBaseRelativePath</c>); a query, a fragment and slashes at the end are ignored. A help page and
    /// an unknown page lead to the index.
    /// </summary>
    public static string TopicForPath(string? relativePath)
    {
        var path = relativePath ?? "";
        var cut = path.IndexOfAny(['?', '#']);
        path = (cut >= 0 ? path[..cut] : path).Trim('/');
        return Pages.GetValueOrDefault(path, HelpTopics.Index);
    }

    /// <summary>
    /// The topic of a Settings card. A card that is not in the table leads to the Settings overview.
    /// </summary>
    public static string TopicForCard(string caption) => Cards.GetValueOrDefault(caption, "pages/settings");

    /// <summary>
    /// True when the card caption has its own entry.
    /// </summary>
    public static bool HasCard(string caption) => Cards.ContainsKey(caption);

    /// <summary>
    /// Every topic that a page or card points to.
    /// </summary>
    public static IEnumerable<string> MappedTopics => Pages.Values.Concat(Cards.Values).Distinct();
}
