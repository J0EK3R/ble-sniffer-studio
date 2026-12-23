// Tests of the Markdown rendering of the help: nothing in a topic can run a script or reach outside the help.

using BleSnifferStudio.UI.Help;
using Xunit;

namespace BleSnifferStudio.UI.Tests.Help;

public sealed class HelpMarkdownTests
{
    private static readonly HashSet<string> Known = ["index", "settings/mqtt", "settings/token"];

    private static string Html(string markdown, string from = "settings/token") => HelpMarkdown.Render(markdown, from, Known.Contains).Html;

    [Theory]
    [InlineData("<script>alert(1)</script>", "<script")]
    [InlineData("text <img src=x onerror=alert(1)> text", "<img")]
    [InlineData("<iframe src=\"https://example.org\"></iframe>", "<iframe")]
    [InlineData("<div onclick=\"x()\">hello</div>", "<div")]
    [InlineData("a <b>bold</b> <style>x{}</style>", "<style")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>", "<a href=\"javascript")]
    public void RawHtmlIsShownAsText(string markdown, string forbidden)
    {
        var html = Html(markdown);
        Assert.DoesNotContain(forbidden, html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;", html); // the angle bracket survives as text
    }

    [Theory]
    [InlineData("[x](javascript:alert(1))")]
    [InlineData("[x](JaVaScRiPt:alert(1))")]
    [InlineData("[x](&#106;avascript:alert(1))")]
    [InlineData("[x](data:text/html;base64,PHNjcmlwdD4=)")]
    [InlineData("[x](file:///c:/windows/win.ini)")]
    [InlineData("[x](mailto:someone@example.org)")]
    [InlineData("[x](//example.org/x)")]
    [InlineData("[x](/etc/passwd)")]
    [InlineData("[x](../../../outside/README.md)")]
    [InlineData("[x](../missing/README.md)")]
    [InlineData("[x](../mqtt/README.md#top)")]
    [InlineData("<javascript:alert(1)>")]
    [InlineData("<file:///c:/x>")]
    [InlineData("<someone@example.org>")]
    public void UnsafeAndBrokenLinksLoseTheirTarget(string markdown)
    {
        var html = Html(markdown);
        Assert.DoesNotContain("href=", html);
    }

    [Fact]
    public void ABrokenLinkIsMarkedAndKeepsItsText()
    {
        var html = Html("see [the thing](../missing/README.md) now");
        Assert.Contains("<span class=\"help-broken\">the thing</span>", html);
    }

    [Fact]
    public void ExternalHttpsLinkOpensInANewTabWithoutAccessToTheApp()
    {
        var html = Html("[Wireshark](https://www.wireshark.org/download.html)");
        Assert.Contains("href=\"https://www.wireshark.org/download.html\"", html);
        Assert.Contains("target=\"_blank\"", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
    }

    [Fact]
    public void AnAngleBracketAddressIsExternalToo()
    {
        var html = Html("<https://example.org/x>");
        Assert.Contains("href=\"https://example.org/x\"", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
    }

    [Fact]
    public void PlainWebAddressesBecomeExternalLinks()
    {
        var html = Html("see https://example.org/x and www.example.org");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "target=\"_blank\"").Count);
    }

    [Fact]
    public void InternalLinkBecomesAnApplicationAddress()
    {
        var html = Html("[MQTT](../mqtt/README.md)");
        Assert.Contains("<a href=\"help/settings/mqtt\">MQTT</a>", html);
        Assert.DoesNotContain("target=", html); // opens inside the help
    }

    [Fact]
    public void ImagesAreReplacedByTheirText()
    {
        var html = Html("before ![a chart](https://example.org/x.png) after");
        Assert.DoesNotContain("<img", html);
        Assert.Contains("a chart", html);
    }

    [Fact]
    public void TablesCodeAndListsRender()
    {
        var html = Html("| a | b |\n|---|---|\n| 1 | `x<y` |\n\n- one\n- two\n\n```\n<script>\n```\n");
        Assert.Contains("<table>", html);
        Assert.Contains("<code>x&lt;y</code>", html);
        Assert.Contains("<li>one</li>", html);
        Assert.DoesNotContain("<script", html);
    }

    [Fact]
    public void TitleIsTheFirstLevelOneHeading()
    {
        var document = HelpMarkdown.Render("# The `Live` page\n\ntext\n\n## Other\n", "index", Known.Contains);
        Assert.Equal("The Live page", document.Title);
        Assert.Equal("", HelpMarkdown.Render("no heading", "index", Known.Contains).Title);
    }
}
