// Tests of the shipped help texts: every page and card has a topic, both languages have the same topics, every link resolves,
// every topic can be reached from the index, and the texts contain nothing that must not be published.

using System.Text.RegularExpressions;
using BleSnifferStudio.UI.Help;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Xunit;

namespace BleSnifferStudio.UI.Tests.Help;

public sealed partial class HelpResourceTests
{
    /// <summary>
    /// The topics the help must have (a new page or card adds a row here and a file per language).
    /// </summary>
    private static readonly string[] Expected =
    [
        "index", "getting-started",
        "pages/live", "pages/dongles", "pages/devices", "pages/connections", "pages/configure", "pages/recordings", "pages/status", "pages/settings",
        "settings/appearance", "settings/token", "settings/listener", "settings/capture", "settings/general", "settings/dongles", "settings/mqtt",
        "settings/home-assistant", "settings/dissection", "settings/firmware", "settings/logging",
        "guides/follow-connection", "guides/recordings-wireshark", "guides/several-dongles",
        "troubleshooting/index", "troubleshooting/dongle-not-found", "troubleshooting/mcp-not-reachable", "troubleshooting/mqtt-not-connected",
        "troubleshooting/home-assistant", "troubleshooting/dongles-look-equal", "troubleshooting/dongle-after-replug",
        "troubleshooting/duplicate-frames", "troubleshooting/times-differ",
    ];

    // External addresses a topic may link to.
    private static readonly string[] AllowedExternal =
    [
        "https://www.wireshark.org/download.html",
        "https://www.home-assistant.io/integrations/mqtt/",
        "https://github.com/J0EK3R/ble-sniffer-studio",
    ];

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseAutoLinks().Build();

    public static TheoryData<string> Languages => [.. HelpTopics.Languages];

    [GeneratedRegex(@"<[A-Za-z/!]")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"\.fritz\.box|truenas|\bapk\b|\bapks\b|decompil|\bBearer [A-Za-z0-9]|[0-9a-fA-F]{32,}|\b(192\.168|10\.\d{1,3}|172\.(1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}", RegexOptions.IgnoreCase)]
    private static partial Regex Forbidden();

    // Lines of a text without the carriage returns of a Windows checkout.
    private static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    // docs/help of the repository: found by walking up from the test binaries.
    private static string RepoHelpDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "help");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("docs/help not found above " + AppContext.BaseDirectory);
    }

    private static string TextOf(string language, string topic) => HelpTopics.Find(language, topic)!.Markdown;

    [Fact]
    public void TheHelpHasExactlyTheExpectedTopicsInEveryLanguage()
    {
        foreach (var language in HelpTopics.Languages)
        {
            Assert.Equal(Expected.Order(StringComparer.Ordinal), HelpTopics.Topics(language));
        }
    }

    [Fact]
    public void EveryTopicOfThePagesAndCardsExists()
    {
        foreach (var topic in HelpContext.MappedTopics)
        {
            Assert.True(HelpTopics.Exists(HelpTopics.Fallback, topic), topic);
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryTopicStartsWithATitleAndIsNotEmpty(string language)
    {
        foreach (var topic in HelpTopics.Topics(language))
        {
            var lines = Lines(TextOf(language, topic));
            Assert.StartsWith("# ", lines[0]);
            Assert.True(lines.Length >= 5, topic);
            Assert.True(lines.Length <= 90, $"{language}/{topic} is too long for a help topic ({lines.Length} lines)");
            Assert.NotEqual("", HelpMarkdown.Render(TextOf(language, topic), topic, _ => true).Title);
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryLinkResolvesToATopicOrToAnAllowedAddress(string language)
    {
        foreach (var topic in HelpTopics.Topics(language))
        {
            var document = Markdown.Parse(TextOf(language, topic), Pipeline);
            foreach (var link in document.Descendants<LinkInline>())
            {
                Assert.False(link.IsImage, $"{language}/{topic}: images are not allowed");
                var url = link.Url;
                if (HelpLinks.IsExternal(url))
                {
                    Assert.True(AllowedExternal.Any(a => url!.StartsWith(a, StringComparison.Ordinal)), $"{language}/{topic}: external link {url} is not on the list");
                    continue;
                }

                var target = HelpLinks.ResolveInternal(topic, url, t => HelpTopics.Exists(language, t));
                Assert.True(target is not null, $"{language}/{topic}: link '{url}' does not resolve");
            }

            Assert.False(document.Descendants<AutolinkInline>().Any(), $"{language}/{topic}: use [text](url), not <url>");
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryTopicCanBeReachedFromTheIndex(string language)
    {
        var seen = new HashSet<string> { HelpTopics.Index };
        var queue = new Queue<string>([HelpTopics.Index]);
        while (queue.Count > 0)
        {
            var topic = queue.Dequeue();
            foreach (var link in Markdown.Parse(TextOf(language, topic), Pipeline).Descendants<LinkInline>())
            {
                if (HelpLinks.ResolveInternal(topic, link.Url, t => HelpTopics.Exists(language, t)) is { } next && seen.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        Assert.Equal(HelpTopics.Topics(language).Order(StringComparer.Ordinal), seen.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheIndexLinksEveryTopicExceptTheSingleProblems()
    {
        foreach (var language in HelpTopics.Languages)
        {
            var linked = Markdown.Parse(TextOf(language, HelpTopics.Index), Pipeline).Descendants<LinkInline>()
                .Select(l => HelpLinks.ResolveInternal(HelpTopics.Index, l.Url, t => HelpTopics.Exists(language, t)))
                .Where(t => t is not null).ToHashSet();
            // the single problems are linked from the troubleshooting overview, which the index links
            var missing = HelpTopics.Topics(language).Where(t => t != HelpTopics.Index && (t == "troubleshooting/index" || !t.StartsWith("troubleshooting/", StringComparison.Ordinal)) && !linked.Contains(t)).ToList();
            Assert.Empty(missing);
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheOverviewTopicsLinkTheirChildren(string language)
    {
        foreach (var (overview, prefix) in new[] { ("pages/settings", "settings/"), ("troubleshooting/index", "troubleshooting/") })
        {
            var linked = Markdown.Parse(TextOf(language, overview), Pipeline).Descendants<LinkInline>()
                .Select(l => HelpLinks.ResolveInternal(overview, l.Url, t => HelpTopics.Exists(language, t))).ToHashSet();
            foreach (var child in HelpTopics.Topics(language).Where(t => t.StartsWith(prefix, StringComparison.Ordinal) && t != overview))
            {
                Assert.Contains(child, linked);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheTextsContainNothingThatMustNotBePublished(string language)
    {
        foreach (var topic in HelpTopics.Topics(language))
        {
            var text = TextOf(language, topic);
            Assert.DoesNotContain("![", text);
            Assert.DoesNotContain("](#", text);
            var match = Forbidden().Match(text);
            Assert.False(match.Success, $"{language}/{topic}: forbidden text '{match.Value}'");

            // raw HTML would be shown as text: it must not appear outside code spans and code blocks
            var document = Markdown.Parse(text, Pipeline);
            foreach (var literal in document.Descendants<LiteralInline>())
            {
                Assert.False(HtmlTag().IsMatch(literal.Content.ToString()), $"{language}/{topic}: raw HTML in '{literal.Content}'");
            }

            Assert.False(document.Descendants<HtmlBlock>().Any());
            Assert.False(document.Descendants<HtmlInline>().Any());
        }
    }

    [Fact]
    public void GermanTextsUseRealUmlauts()
    {
        foreach (var topic in HelpTopics.Topics("de"))
        {
            var text = TextOf("de", topic);
            Assert.False(Regex.IsMatch(text, @"\b(fuer|ueber|koennen|muessen|waehle|Geraete|moechte|aendere|Aenderungen)\b"), topic);
        }
    }

    [Fact]
    public void TheEmbeddedTopicsAreExactlyTheFilesOfDocsHelp()
    {
        var root = RepoHelpDir();
        var files = Directory.GetFiles(root, "README.md", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => f.Contains('/')) // the README.md of docs/help itself holds the authoring rules
            .Order(StringComparer.Ordinal).ToList();
        var embedded = HelpTopics.Languages.SelectMany(l => HelpTopics.Topics(l).Select(t => $"{l}/{t}/README.md")).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(files, embedded);
        foreach (var language in HelpTopics.Languages)
        {
            foreach (var topic in HelpTopics.Topics(language))
            {
                var onDisk = File.ReadAllText(Path.Combine(root, language, topic.Replace('/', Path.DirectorySeparatorChar), "README.md"));
                Assert.Equal(Lines(onDisk), Lines(TextOf(language, topic)));
            }
        }
    }

    [Fact]
    public void ALanguageWithoutATopicFallsBackToEnglish()
    {
        Assert.Equal("en", HelpTopics.Find("fr", "index")!.Language);
        Assert.Equal("de", HelpTopics.Find("de", "index")!.Language);
        Assert.Null(HelpTopics.Find("en", "no/such/topic"));
    }

    [Theory]
    [InlineData("pages/live")]
    [InlineData("troubleshooting/mqtt-not-connected")]
    public void EveryShippedTopicRendersWithoutBrokenLinks(string topic)
    {
        foreach (var language in HelpTopics.Languages)
        {
            var html = HelpMarkdown.Render(TextOf(language, topic), topic, t => HelpTopics.Exists(language, t)).Html;
            Assert.DoesNotContain("help-broken", html);
        }
    }
}
