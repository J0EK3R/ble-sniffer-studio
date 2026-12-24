// Marker type of the string resources of the UI (Strings.resx = English, Strings.de.resx = German).

namespace BleSnifferStudio.UI;

/// <summary>
/// Type argument of <c>IStringLocalizer&lt;Strings&gt;</c>. The resource key is the English source text: a text that has no
/// entry in the current culture falls back to the neutral English entry (and, in the worst case, to the key itself), so a
/// forgotten translation is never a blank. The completeness tests keep both files in step with the sources.
/// </summary>
public sealed class Strings
{
    /// <summary>
    /// Marks an English text of a static table (where no localizer instance exists yet) as a resource key and returns it
    /// unchanged. The caller looks the result up with the localizer when it shows it; the completeness test finds the marker.
    /// </summary>
    /// <param name="englishText">The English source text.</param>
    public static string Key(string englishText) => englishText;
}
