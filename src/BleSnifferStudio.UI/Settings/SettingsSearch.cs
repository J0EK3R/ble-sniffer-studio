// Search and filter over the settings: which fields and special blocks match a query, per leaf of the tree.
//
// The search looks at the label, the explanation, the key (section.key), the names of the topics the setting lives under and the
// current value (the draft text). It never sees passwords or tokens: they are not catalog fields, and the special blocks
// only contribute fixed words, never values.

using BleSnifferStudio.Config;

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// Words that find a special block (it has no label and help text of its own that the search could read).
/// </summary>
public static class SpecialCards
{
    /// <summary>
    /// The fixed search words of a special block (English, like the UI).
    /// </summary>
    public static string Words(SpecialCard card) => card switch
    {
        SpecialCard.Appearance => "theme dark light colour color scheme system",
        SpecialCard.Files => "config file data directory token file recordings folder path explorer",
        SpecialCard.Token => "access token login link copy claude command regenerate new",
        SpecialCard.DongleList => "dongle entries serial port label add detect remove trash enabled",
        SpecialCard.FirmwareUpdate => "firmware update flash uf2 bootloader download check",
        SpecialCard.Lan => "lan firewall plain http 0.0.0.0 other pcs network",
        SpecialCard.MqttPassword => "password secret test connection broker",
        _ => "",
    };
}

/// <summary>
/// One match.
/// </summary>
/// <param name="Leaf">The leaf the match lives in.</param>
/// <param name="FieldId">The matching setting, or null for a special block.</param>
/// <param name="Card">The matching special block, or null for a setting.</param>
public sealed record SearchHit(SettingsNode Leaf, string? FieldId, SpecialCard? Card);

/// <summary>
/// The outcome of a search.
/// </summary>
/// <param name="Terms">The words searched for (for the highlight).</param>
/// <param name="Hits">Every match in tree order.</param>
public sealed record SearchResult(IReadOnlyList<string> Terms, IReadOnlyList<SearchHit> Hits)
{
    /// <summary>Number of matching settings and blocks.</summary>
    public int Count => Hits.Count;

    /// <summary>Number of leaves with a match.</summary>
    public int TopicCount => Hits.Select(h => h.Leaf.Path).Distinct().Count();

    /// <summary>
    /// Matches per node path: the leaves and, summed up, their parents. Nodes without a match are not in the dictionary.
    /// </summary>
    public IReadOnlyDictionary<string, int> CountsByNode
    {
        get
        {
            var counts = new Dictionary<string, int>();
            foreach (var hit in Hits)
            {
                counts[hit.Leaf.Path] = counts.GetValueOrDefault(hit.Leaf.Path) + 1;
                if (SettingsTree.Parent(hit.Leaf) is { } parent)
                {
                    counts[parent.Path] = counts.GetValueOrDefault(parent.Path) + 1;
                }
            }

            return counts;
        }
    }

    /// <summary>
    /// What one leaf lets through; null when the leaf has no match.
    /// </summary>
    public LeafFilter? For(SettingsNode leaf)
    {
        var mine = Hits.Where(h => h.Leaf.Path == leaf.Path).ToList();
        return mine.Count == 0 ? null : new LeafFilter(mine.Where(h => h.FieldId is not null).Select(h => h.FieldId!).ToHashSet(),
            mine.Where(h => h.Card is not null).Select(h => h.Card!.Value).ToHashSet(), Terms);
    }
}

/// <summary>
/// The search itself (pure: no UI, no service).
/// </summary>
public static class SettingsSearch
{
    /// <summary>
    /// The default of a setting as the page shows values (list: comma separated, bool: true / false).
    /// </summary>
    public static string DefaultText(SettingField field) => field.Get(new Settings()) switch
    {
        null => "",
        System.Text.Json.Nodes.JsonArray list => string.Join(", ", list.Select(i => i?.ToString())),
        { } value => value.GetValueKind() is System.Text.Json.JsonValueKind.True ? "true" : value.GetValueKind() is System.Text.Json.JsonValueKind.False ? "false" : value.ToString(),
    };

    /// <summary>
    /// Finds the settings and special blocks that match.
    /// </summary>
    /// <param name="query">The typed text; every word must occur (case-insensitive) in a setting's text.</param>
    /// <param name="onlyChanged">Only settings that differ from their default (with a query: both must hold).</param>
    /// <param name="valueOf">The current text of a setting (the draft).</param>
    /// <param name="hasDongleEntries">The dongle list has entries (it counts as changed from the default then).</param>
    /// <param name="translate">Looks an English text up in the UI language; with it a word of either language finds a setting. Null = English only.</param>
    public static SearchResult Run(string? query, bool onlyChanged, Func<SettingField, string> valueOf, bool hasDongleEntries = false, Func<string, string>? translate = null)
    {
        translate ??= text => text;
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var hits = new List<SearchHit>();
        foreach (var leaf in SettingsTree.Leaves)
        {
            var path = TopicNames(leaf, translate);
            foreach (var field in SettingsTree.FieldsOf(leaf))
            {
                var value = valueOf(field);
                if (onlyChanged && string.Equals(value.Trim(), DefaultText(field).Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Matches(terms, $"{field.Label} {translate(field.Label)} {field.Help} {translate(field.Help)} {field.Id} {path} {value}"))
                {
                    hits.Add(new SearchHit(leaf, field.Id, null));
                }
            }

            foreach (var card in leaf.Cards)
            {
                var allowed = !onlyChanged || (card == SpecialCard.DongleList && hasDongleEntries);
                if (allowed && Matches(terms, $"{SpecialCards.Words(card)} {translate(SpecialCards.Words(card))} {path}"))
                {
                    hits.Add(new SearchHit(leaf, null, card));
                }
            }
        }

        return new SearchResult(terms, hits);
    }

    // The title of the leaf and of its parent: searching "mqtt" finds everything under MQTT.
    // The names of both languages are included, so "Verbindung" and "Connection" find the same topic.
    private static string TopicNames(SettingsNode leaf, Func<string, string> translate) =>
        $"{SettingsTree.Parent(leaf)?.Title} {leaf.Title} {translate(SettingsTree.Parent(leaf)?.Title ?? "")} {translate(leaf.Title)}";

    // Every term occurs somewhere in the text.
    private static bool Matches(string[] terms, string haystack) => terms.All(t => haystack.Contains(t, StringComparison.OrdinalIgnoreCase));
}
