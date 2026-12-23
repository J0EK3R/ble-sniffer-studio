// Tests of the link rules of the help: which relative links open a topic and which are refused.

using BleSnifferStudio.UI.Help;
using Xunit;

namespace BleSnifferStudio.UI.Tests.Help;

public sealed class HelpLinksTests
{
    // A small topic tree stands in for the embedded help.
    private static readonly HashSet<string> Known = ["index", "pages/live", "pages/settings", "settings/mqtt", "settings/token", "settings/home-assistant"];

    private static string? Resolve(string from, string? href) => HelpLinks.ResolveInternal(from, href, Known.Contains);

    [Theory]
    [InlineData("settings/token", "../mqtt/README.md", "settings/mqtt")]
    [InlineData("settings/token", "../../pages/live/README.md", "pages/live")]
    [InlineData("settings/mqtt", "../home-assistant/README.md", "settings/home-assistant")]
    [InlineData("settings/mqtt", "./../token/README.md", "settings/token")]
    [InlineData("pages/settings", "../../index/README.md", "index")]
    [InlineData("index", "../pages/live/README.md", "pages/live")]
    [InlineData("pages", "live/README.md", "pages/live")]
    public void AcceptsRelativeReadmeLinksToExistingTopics(string from, string href, string expected) =>
        Assert.Equal(expected, Resolve(from, href));

    [Theory]
    [InlineData("../../../x/README.md")]            // leaves the topic tree
    [InlineData("..\\..\\x\\README.md")]            // backslashes
    [InlineData("/etc/passwd")]                      // absolute path
    [InlineData("/index/README.md")]                 // absolute, even with a topic name
    [InlineData("//evil/x/README.md")]               // network path
    [InlineData("C:\\x")]                            // drive
    [InlineData("http://x/README.md")]               // scheme
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("file:///c:/x/README.md")]
    [InlineData("mailto:a@b.c")]
    [InlineData("../mqtt/README.md#a")]              // fragment
    [InlineData("../mqtt/README.md?x=1")]            // query
    [InlineData("%2e%2e/mqtt/README.md")]            // escaped dots
    [InlineData("..//mqtt/README.md")]               // empty segment
    [InlineData("../mqtt/readme.md")]                // wrong case
    [InlineData("../mqtt/")]                         // not a README
    [InlineData("../mqtt")]
    [InlineData("../unknown/README.md")]             // no such topic
    [InlineData("../mqtt/README.md ")]               // white space
    [InlineData("../mqtt/\u0000README.md")]          // control character
    [InlineData("")]
    [InlineData(null)]
    public void RefusesEverythingElse(string? href) => Assert.Null(Resolve("settings/token", href));

    [Fact]
    public void PoppingAboveTheRootIsRefused()
    {
        Assert.Null(Resolve("index", "../../README.md"));
        Assert.Null(Resolve("index", "../../../pages/live/README.md"));
    }

    [Theory]
    [InlineData("https://example.org/a", true)]
    [InlineData("http://example.org", true)]
    [InlineData("HTTPS://example.org", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,x", false)]
    [InlineData("file:///c:/x", false)]
    [InlineData("mailto:a@b.c", false)]
    [InlineData("//example.org/x", false)]
    [InlineData("ftp://example.org", false)]
    [InlineData("https://", false)]
    [InlineData("../x/README.md", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyHttpAndHttpsLeaveTheHelp(string? href, bool expected) => Assert.Equal(expected, HelpLinks.IsExternal(href));
}
