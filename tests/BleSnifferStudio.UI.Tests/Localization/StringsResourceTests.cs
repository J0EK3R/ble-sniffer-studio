// Completeness of the UI resources: both languages have the same keys, every text the UI shows has an entry, nothing is left over.

using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI.SettingsPanel;
using Xunit;

namespace BleSnifferStudio.UI.Tests.Localization;

/// <summary>
/// Keeps <c>Strings.resx</c> (English) and <c>Strings.de.resx</c> (German) in step with the sources.
/// </summary>
public sealed partial class StringsResourceTests
{
    // A string literal of C# (escaped quotes allowed), used inside L["..."], Strings.Key("...") and t("...") of the sources.
    [GeneratedRegex(@"\b(?:L\[|Strings\.Key\(|t\()""((?:[^""\\\r\n]|\\.)*)""")]
    private static partial Regex SourceText();

    private static readonly ResourceManager Manager = new(typeof(Strings));

    private static Dictionary<string, string> Load(CultureInfo culture)
    {
        // tryParents false: only the entries of exactly this file, not the English fallback
        var set = Manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
        return set.Cast<System.Collections.DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "BleSnifferStudio.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("repository root not found"), "src", "BleSnifferStudio.UI");
    }

    // Every English text the UI looks up: the literals of the sources, the catalog (labels and explanations), the tree titles and
    // the search words of the special blocks.
    private static HashSet<string> UsedKeys()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var files = Directory.EnumerateFiles(SourceRoot(), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".razor") || f.EndsWith(".cs")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        foreach (var file in files)
        {
            foreach (Match m in SourceText().Matches(File.ReadAllText(file)))
            {
                used.Add(m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\"));
            }
        }

        foreach (var field in SettingsCatalog.Fields)
        {
            used.Add(field.Label);
            used.Add(field.Help);
        }

        foreach (var node in SettingsTree.All)
        {
            used.Add(node.Title);
        }

        foreach (var card in Enum.GetValues<SpecialCard>())
        {
            used.Add(SpecialCards.Words(card));
        }

        used.Remove(""); // an empty hint is not a text
        return used;
    }

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de");

    // Looks a key up like the localizer does: the part before "|" is the English text of keys that need a context.
    private static string EnglishOf(string key) => key.Split('|')[0];

    /// <summary>
    /// Both resource files carry exactly the same keys, so no language has a hole or a leftover.
    /// </summary>
    [Fact]
    public void EnglishAndGermanHaveTheSameKeys()
    {
        var english = Load(CultureInfo.InvariantCulture).Keys;
        var german = Load(German).Keys;
        Assert.Empty(english.Except(german));
        Assert.Empty(german.Except(english));
    }

    /// <summary>
    /// Every German entry is filled, and uses the same placeholders as its English source.
    /// </summary>
    [Fact]
    public void GermanEntriesAreFilledAndKeepThePlaceholders()
    {
        var english = Load(CultureInfo.InvariantCulture);
        foreach (var (key, value) in Load(German))
        {
            Assert.False(string.IsNullOrWhiteSpace(value), $"empty German text for \"{key}\"");
            Assert.Equal(Placeholders(english[key]), Placeholders(value));
        }
    }

    private static string Placeholders(string text) => string.Join(",", Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Order());

    /// <summary>
    /// The English file holds the English text itself (for the keys with a context: the text before the bar).
    /// </summary>
    [Fact]
    public void EnglishValuesAreTheSourceTexts()
    {
        foreach (var (key, value) in Load(CultureInfo.InvariantCulture))
        {
            Assert.Equal(EnglishOf(key), value);
        }
    }

    /// <summary>
    /// Every text the sources, the catalog and the tree show has an entry (a new text without a translation fails here).
    /// </summary>
    [Fact]
    public void EveryTextOfTheUiHasAnEntry()
    {
        var keys = Load(CultureInfo.InvariantCulture).Keys;
        var used = UsedKeys();
        Assert.True(used.Count > 400, "the source scan found too few texts"); // guards against a scan that silently finds nothing
        Assert.Empty(used.Except(keys));
    }

    /// <summary>
    /// No entry is left over after a text was removed or reworded.
    /// </summary>
    [Fact]
    public void NoEntryIsUnused()
    {
        var keys = Load(CultureInfo.InvariantCulture).Keys;
        Assert.Empty(keys.Except(UsedKeys()));
    }
}
