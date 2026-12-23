// Ordered bag of decoded fields; insertion order is the order of the keys in the JSON output.

namespace BleSnifferStudio.Model;

/// <summary>
/// Insertion-ordered dictionary of decoded frame fields (values are string, int, double or bool).
/// </summary>
public sealed class FieldBag : OrderedDictionary<string, object>
{
    /// <summary>
    /// Returns the string value of <paramref name="key"/>, or null if absent or not a string.
    /// </summary>
    public string? Str(string key) => TryGetValue(key, out var v) ? v as string : null;

    /// <summary>
    /// Returns the integer value of <paramref name="key"/>, or null if absent or not an int.
    /// </summary>
    public int? Int(string key) => TryGetValue(key, out var v) && v is int i ? i : null;
}
