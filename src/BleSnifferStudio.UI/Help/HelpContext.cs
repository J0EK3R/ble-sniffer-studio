// Which help topic belongs to which page and to which node of the Settings tree. One table for the layout icon and the tests.

using BleSnifferStudio.UI.SettingsPanel;

namespace BleSnifferStudio.UI.Help;

/// <summary>
/// Maps pages and Settings nodes to their help topic.
/// </summary>
internal static class HelpContext
{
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
        ["settings"] = "pages/settings", // the overview; the page itself answers with the topic of its node (see TopicForPath)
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
        if (path.StartsWith("settings/", StringComparison.OrdinalIgnoreCase))
        {
            // a node of the settings tree has its own topic; an unknown address shows the overview
            return SettingsTree.Find(path["settings/".Length..])?.HelpTopic ?? "pages/settings";
        }

        return string.Equals(path, "settings", StringComparison.OrdinalIgnoreCase) ? SettingsTree.Default.HelpTopic : Pages.GetValueOrDefault(path, HelpTopics.Index);
    }

    /// <summary>
    /// Every topic that a page or a node of the settings tree points to.
    /// </summary>
    public static IEnumerable<string> MappedTopics => SettingsTree.All.Select(n => n.HelpTopic).Concat(Pages.Values).Distinct();
}
