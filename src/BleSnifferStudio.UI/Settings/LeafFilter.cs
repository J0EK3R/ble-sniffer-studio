// What a search lets through inside one leaf.

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// The part of a leaf that matches the current search. A leaf shows only these rows and blocks while a search is active.
/// </summary>
/// <param name="FieldIds">Ids of the matching settings.</param>
/// <param name="Cards">The special blocks that match.</param>
/// <param name="Terms">The search terms (for the highlight).</param>
public sealed record LeafFilter(IReadOnlySet<string> FieldIds, IReadOnlySet<SpecialCard> Cards, IReadOnlyList<string> Terms);
