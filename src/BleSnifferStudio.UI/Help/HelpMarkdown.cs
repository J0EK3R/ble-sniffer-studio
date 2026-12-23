// Turns the Markdown of a help topic into safe HTML: raw HTML is switched off, links are rewritten or removed.

using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace BleSnifferStudio.UI.Help;

/// <summary>
/// A rendered topic.
/// </summary>
/// <param name="Title">Text of the first level 1 heading (empty when there is none).</param>
/// <param name="Html">HTML of the whole topic; safe to show as markup.</param>
internal sealed record HelpDocument(string Title, string Html);

/// <summary>
/// Markdown renderer of the help. Safety by construction: raw HTML in a topic is shown as text, a link keeps its target only
/// when it is a relative link to an existing topic or an absolute http(s) link, and images are replaced by their text.
/// </summary>
internal static class HelpMarkdown
{
    // Tables and plain web addresses; DisableHtml makes "<script>" text instead of markup.
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseAutoLinks()
        .DisableHtml()
        .Build();

    /// <summary>
    /// Renders one topic.
    /// </summary>
    /// <param name="markdown">The Markdown source of the topic.</param>
    /// <param name="fromTopic">Topic path of the source, the base of its relative links.</param>
    /// <param name="exists">Tells whether a topic exists (internal links to other topics are dropped).</param>
    public static HelpDocument Render(string markdown, string fromTopic, Func<string, bool> exists)
    {
        var document = Markdown.Parse(markdown, Pipeline);
        // the tree is changed while it is walked: take the list first
        foreach (var link in document.Descendants<LinkInline>().ToList())
        {
            Rewrite(link, fromTopic, exists);
        }

        // <https://...> and <javascript:...> are a different inline type than [text](url)
        foreach (var auto in document.Descendants<AutolinkInline>().ToList())
        {
            RewriteAutolink(auto);
        }

        return new HelpDocument(TitleOf(document), document.ToHtml(Pipeline));
    }

    // Decides what one link or image becomes.
    private static void Rewrite(LinkInline link, string fromTopic, Func<string, bool> exists)
    {
        if (link.IsImage)
        {
            // no images in the help: the alternative text stays
            ReplaceByChildren(link, broken: false);
        }
        else if (HelpLinks.ResolveInternal(fromTopic, link.Url, exists) is { } topic)
        {
            // relative to the base address of the application, so Blazor navigates inside the app
            link.Url = "help/" + topic;
        }
        else if (HelpLinks.IsExternal(link.Url))
        {
            var attributes = link.GetAttributes();
            attributes.AddProperty("target", "_blank");
            attributes.AddProperty("rel", "noopener noreferrer");
        }
        else
        {
            ReplaceByChildren(link, broken: true);
        }
    }

    // An angle bracket address keeps its target only when it is an http(s) address; otherwise it is shown as text.
    private static void RewriteAutolink(AutolinkInline auto)
    {
        if (!auto.IsEmail && HelpLinks.IsExternal(auto.Url))
        {
            var attributes = auto.GetAttributes();
            attributes.AddProperty("target", "_blank");
            attributes.AddProperty("rel", "noopener noreferrer");
        }
        else
        {
            auto.ReplaceBy(new LiteralInline(auto.Url));
        }
    }

    // Replaces a link by its text; a broken link is wrapped in a marked span so a test (and the eye) can find it.
    private static void ReplaceByChildren(LinkInline link, bool broken)
    {
        var replacement = new ContainerInline();
        // The span tags are inserted after parsing, so DisableHtml (which only stops the parser from reading HTML out of the
        // topic text) does not touch them; they are two fixed strings and never contain text from the topic.
        if (broken)
        {
            replacement.AppendChild(new HtmlInline("<span class=\"help-broken\">"));
        }

        foreach (var child in link.ToList())
        {
            child.Remove();
            replacement.AppendChild(child);
        }

        if (broken)
        {
            replacement.AppendChild(new HtmlInline("</span>"));
        }

        link.ReplaceBy(replacement, copyChildren: false);
    }

    // Plain text of the first level 1 heading.
    private static string TitleOf(MarkdownDocument document)
    {
        var heading = document.Descendants<HeadingBlock>().FirstOrDefault(h => h.Level == 1);
        return heading?.Inline is null ? "" : string.Concat(heading.Inline.Descendants<Inline>().Select(PlainText));
    }

    // Text of a literal or code inline; every other inline contributes through its children.
    private static string PlainText(MarkdownObject inline) => inline switch
    {
        LiteralInline literal => literal.Content.ToString(),
        CodeInline code => code.Content,
        _ => "",
    };
}
