// The help topics of the application: Markdown files that are embedded into this assembly at build time
// (docs/help/<language>/<topic>/README.md) and looked up by name only.

using System.Reflection;
using System.Text.RegularExpressions;

namespace BleSnifferStudio.UI.Help;

/// <summary>
/// A topic text together with the language it was really found in (a missing translation falls back to English).
/// </summary>
/// <param name="Language">Language code of the text, for example <c>de</c>.</param>
/// <param name="Topic">Topic path, for example <c>pages/live</c>.</param>
/// <param name="Markdown">The Markdown source.</param>
internal sealed record HelpText(string Language, string Topic, string Markdown);

/// <summary>
/// Index of the embedded help topics. A topic path from a URL is only ever used as a dictionary key, never as a file
/// name, so no path can reach anything outside the embedded help.
/// </summary>
internal static partial class HelpTopics
{
    /// <summary>
    /// Topic that is shown when no topic is given and that links to all others.
    /// </summary>
    public const string Index = "index";

    /// <summary>
    /// Language that is always complete and used when a text is missing in the chosen language.
    /// </summary>
    public const string Fallback = "en";

    /// <summary>
    /// Languages of the help, the fallback first.
    /// </summary>
    public static IReadOnlyList<string> Languages { get; } = [Fallback, "de"];

    // language -> topic -> name of the embedded resource
    private static readonly Dictionary<string, Dictionary<string, string>> Resources = Scan();

    // Texts are read once; the topics are small.
    private static readonly Dictionary<string, HelpText> Cache = [];

    /// <summary>
    /// Matches a resource name <c>help/&lt;language&gt;/&lt;topic&gt;/README.md</c> after the separators are normalised. A topic is one or
    /// more segments of lower case letters, digits and hyphens.
    /// </summary>
    [GeneratedRegex(@"^help/(?<lang>[a-z]{2})/(?<topic>[a-z0-9-]+(/[a-z0-9-]+)*)/README\.md$")]
    private static partial Regex ResourceName();

    /// <summary>
    /// Matches a valid topic path (used for the topic of a URL before it is looked up).
    /// </summary>
    [GeneratedRegex(@"^[a-z0-9-]+(/[a-z0-9-]+)*$")]
    private static partial Regex TopicName();

    /// <summary>
    /// The topics of one language, sorted.
    /// </summary>
    public static IReadOnlyCollection<string> Topics(string language) =>
        Resources.TryGetValue(language, out var topics) ? [.. topics.Keys.Order(StringComparer.Ordinal)] : [];

    /// <summary>
    /// True when the language has a text for the topic.
    /// </summary>
    public static bool Exists(string language, string topic) => Resources.TryGetValue(language, out var topics) && topics.ContainsKey(topic);

    /// <summary>
    /// True when the string is a well-formed topic path (it says nothing about whether the topic exists).
    /// </summary>
    public static bool IsValidName(string? topic) => topic is { Length: > 0 and <= 120 } && TopicName().IsMatch(topic);

    /// <summary>
    /// Normalises the topic of a URL: no topic or trailing slashes mean the index.
    /// </summary>
    public static string Normalise(string? topic) => string.IsNullOrWhiteSpace(topic) ? Index : topic.Trim('/');

    /// <summary>
    /// Finds the text of a topic in the chosen language, then in English. Null when the topic does not exist.
    /// </summary>
    public static HelpText? Find(string language, string topic)
    {
        foreach (var candidate in new[] { language, Fallback }.Distinct())
        {
            if (Resources.TryGetValue(candidate, out var topics) && topics.TryGetValue(topic, out var resource))
            {
                return Load(candidate, topic, resource);
            }
        }

        return null;
    }

    // Reads a text once and keeps it.
    private static HelpText Load(string language, string topic, string resource)
    {
        lock (Cache)
        {
            var key = language + "/" + topic;
            if (!Cache.TryGetValue(key, out var text))
            {
                using var stream = typeof(HelpTopics).Assembly.GetManifestResourceStream(resource)!;
                using var reader = new StreamReader(stream);
                text = new HelpText(language, topic, reader.ReadToEnd());
                Cache[key] = text;
            }

            return text;
        }
    }

    // Builds the index from the names of the embedded resources.
    private static Dictionary<string, Dictionary<string, string>> Scan()
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var name in typeof(HelpTopics).Assembly.GetManifestResourceNames())
        {
            // MSBuild gives backslashes in RecursiveDir on Windows
            var match = ResourceName().Match(name.Replace('\\', '/'));
            if (!match.Success)
            {
                continue;
            }

            var language = match.Groups["lang"].Value;
            if (!result.TryGetValue(language, out var topics))
            {
                topics = new Dictionary<string, string>(StringComparer.Ordinal);
                result[language] = topics;
            }

            topics[match.Groups["topic"].Value] = name;
        }

        return result;
    }
}
