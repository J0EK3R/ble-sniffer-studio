// What the Settings page remembers about how it looks, while the user moves between nodes and pages inside one tab.

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// View state of the Settings page: which tree nodes are open, the search, and the last result of a save. One instance per
/// scope (tab or window), so the page looks the same when the user comes back.
/// </summary>
public sealed class SettingsViewState
{
    /// <summary>
    /// Paths of the tree nodes that are expanded. Empty at the start: the page opens the selected top node.
    /// </summary>
    public HashSet<string> Expanded { get; } = [];

    /// <summary>
    /// Leaves whose "Advanced" area is shown open (the operator was taken to a setting inside it).
    /// </summary>
    public HashSet<string> AdvancedOpen { get; } = [];

    /// <summary>
    /// The text in the search field.
    /// </summary>
    public string Query { get; set; } = "";

    /// <summary>
    /// The filter "only settings that differ from the default".
    /// </summary>
    public bool OnlyChanged { get; set; }

    /// <summary>
    /// The node that was open before the search began (restored when it ends); null = none remembered.
    /// </summary>
    public string? NodeBeforeSearch { get; set; }

    /// <summary>
    /// The operator picked a node in the tree since the query last changed: the right side then shows that node only; otherwise
    /// it shows all hits of the search.
    /// </summary>
    public bool Picked { get; set; }

    /// <summary>
    /// Text of the last save (shown in the save bar until dismissed), null = none.
    /// </summary>
    public string? Message { get; set; }

    /// <summary>
    /// The last save worked (false: <see cref="Message"/> is an error).
    /// </summary>
    public bool MessageOk { get; set; }

    /// <summary>
    /// True while a search or the filter is active.
    /// </summary>
    public bool Filtering => Query.Trim().Length > 0 || OnlyChanged;
}
