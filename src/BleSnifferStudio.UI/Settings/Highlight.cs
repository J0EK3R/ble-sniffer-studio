// Splits a text into plain and matching parts for the search highlight. The parts are rendered as text (never as HTML).

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// Marks the places of a text where search terms occur.
/// </summary>
public static class Highlight
{
    /// <summary>
    /// One part of a text.
    /// </summary>
    /// <param name="Text">The characters of the part.</param>
    /// <param name="IsMatch">The part is a hit.</param>
    public readonly record struct Segment(string Text, bool IsMatch);

    /// <summary>
    /// Cuts <paramref name="text"/> into consecutive parts; every occurrence of any term (case-insensitive) is a match part.
    /// Overlapping and touching hits are merged. Without terms the whole text is one plain part.
    /// </summary>
    /// <param name="text">The text to show.</param>
    /// <param name="terms">The search terms.</param>
    public static IReadOnlyList<Segment> Split(string? text, IReadOnlyList<string>? terms)
    {
        text ??= "";
        var ranges = new List<(int Start, int End)>();
        foreach (var term in terms ?? [])
        {
            for (var at = term.Length == 0 ? -1 : text.IndexOf(term, StringComparison.OrdinalIgnoreCase); at >= 0;
                at = text.IndexOf(term, at + term.Length, StringComparison.OrdinalIgnoreCase))
            {
                ranges.Add((at, at + term.Length));
            }
        }

        var parts = new List<Segment>();
        var pos = 0;
        foreach (var (start, end) in Merge(ranges))
        {
            if (start > pos)
            {
                parts.Add(new Segment(text[pos..start], false));
            }

            parts.Add(new Segment(text[start..end], true));
            pos = end;
        }

        if (pos < text.Length || parts.Count == 0)
        {
            parts.Add(new Segment(text[pos..], false));
        }

        return parts;
    }

    // Sorted ranges with overlapping or touching ones joined.
    private static List<(int Start, int End)> Merge(List<(int Start, int End)> ranges)
    {
        var merged = new List<(int Start, int End)>();
        foreach (var range in ranges.OrderBy(r => r.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }
}
