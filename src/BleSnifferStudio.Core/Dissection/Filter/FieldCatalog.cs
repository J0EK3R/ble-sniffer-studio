// Catalog of the field names a display filter may use: built-in names, pseudo fields and names added by dissector modules.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Optional interface of an <see cref="IDissectorModule"/>: lists the field abbreviations the module emits,
/// so the display filter knows them (and can suggest them in error messages).
/// </summary>
public interface IFieldProvider
{
    /// <summary>
    /// Abbreviations of all fields of the module's dissectors.
    /// </summary>
    IEnumerable<string> FieldNames { get; }
}

/// <summary>
/// The set of valid filter field names.
/// </summary>
public sealed class FieldCatalog
{
    /// <summary>
    /// Pseudo fields that are computed from the whole frame instead of a tree node.
    /// </summary>
    public static readonly string[] Pseudo =
        ["proto", "dir", "seq", "summary", "len", "malformed", "inferred", "encrypted", "truncated", "warning", "error", "frame.dongle"];

    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private readonly List<string> _families = [];

    /// <summary>
    /// Creates a catalog with the built-in BLE names and the pseudo fields.
    /// </summary>
    public FieldCatalog()
    {
        foreach (var name in BleFields.Names.Concat(Pseudo))
        {
            _names.Add(name);
        }

        _families.AddRange(BleFields.Families);
    }

    /// <summary>
    /// Adds the names of a module (if it implements <see cref="IFieldProvider"/>).
    /// </summary>
    public void Add(IDissectorModule module)
    {
        if (module is IFieldProvider provider)
        {
            foreach (var name in provider.FieldNames)
            {
                _names.Add(name);
            }
        }
    }

    /// <summary>
    /// All plain names, sorted.
    /// </summary>
    public IReadOnlyList<string> Names => _names.Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// True if <paramref name="name"/> may be used in a filter.
    /// </summary>
    public bool Contains(string name) => _names.Contains(name) || _families.Any(f => name.StartsWith(f, StringComparison.Ordinal) && name.Length > f.Length);

    /// <summary>
    /// Up to <paramref name="max"/> names that look like <paramref name="name"/> (same prefix or a small edit distance).
    /// </summary>
    public IReadOnlyList<string> Suggest(string name, int max = 5)
    {
        var scored = _names.Select(n => (Name: n, Score: Distance(name, n))).Where(t => t.Score <= Math.Max(2, name.Length / 4));
        var byPrefix = _names.Where(n => n.StartsWith(name, StringComparison.Ordinal)).Select(n => (Name: n, Score: 0));
        return byPrefix.Concat(scored).OrderBy(t => t.Score).ThenBy(t => t.Name, StringComparer.Ordinal).Select(t => t.Name).Distinct().Take(max).ToList();
    }

    // Levenshtein distance (names are short, so the quadratic cost does not matter).
    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }

        return row[b.Length];
    }
}
