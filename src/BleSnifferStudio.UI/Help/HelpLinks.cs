// Link rules of the help: which href of a topic may open another topic, and which one may leave the application.

namespace BleSnifferStudio.UI.Help;

/// <summary>
/// Pure link resolver of the help. Internal links are relative <c>README.md</c> links as they work on GitHub; everything
/// else is either an external web link or not a link at all.
/// </summary>
internal static class HelpLinks
{
    private const string ReadmeFile = "README.md";

    /// <summary>
    /// Resolves a relative link of one topic to the topic it points to. Returns null for anything that is not a plain
    /// relative link to the <c>README.md</c> of an existing topic: schemes, absolute paths, backslashes, escapes,
    /// fragments, queries, empty segments and paths that leave the topic tree.
    /// </summary>
    /// <param name="fromTopic">Topic that contains the link, for example <c>settings/mqtt</c>.</param>
    /// <param name="href">The link target as written in Markdown.</param>
    /// <param name="exists">Tells whether a topic exists.</param>
    public static string? ResolveInternal(string fromTopic, string? href, Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(href) || href.Any(c => c is '\\' or ':' or '%' or '#' or '?' || char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            return null;
        }

        if (href[0] == '/' || (!href.EndsWith("/" + ReadmeFile, StringComparison.Ordinal) && href != ReadmeFile))
        {
            return null;
        }

        // the directory of the current topic is the topic path itself (topics are folders with a README.md)
        var stack = new List<string>(fromTopic.Split('/'));
        var segments = href.Split('/');
        foreach (var segment in segments[..^1])
        {
            if (segment.Length == 0)
            {
                return null;
            }

            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (stack.Count == 0)
                {
                    return null;
                }

                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            stack.Add(segment);
        }

        var topic = string.Join('/', stack);
        return topic.Length > 0 && exists(topic) ? topic : null;
    }

    /// <summary>
    /// True for an absolute <c>http</c> or <c>https</c> link, the only kind that may leave the help.
    /// </summary>
    public static bool IsExternal(string? href) =>
        !string.IsNullOrWhiteSpace(href)
        && (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        && Uri.TryCreate(href, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https"
        && uri.Host.Length > 0;
}
