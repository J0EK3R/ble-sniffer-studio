// Component tests of the help page, the "?" icon of the layout and the "?" links of the Settings cards.

using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using BleSnifferStudio.UI.Layout;
using BleSnifferStudio.UI.Pages;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests.Help;

public sealed class HelpPageTests : BunitContext
{
    // The stored language choice (the JavaScript helper answers it) and the language of the user interface, which "automatic" follows.
    private void Browser(string stored = "auto", string browser = "en")
    {
        Services.AddLocalization();
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string>("studio.getHelpLang").SetResult(stored);
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(browser);
    }

    private IRenderedComponent<HelpPage> Open(string? topic = null) => Render<HelpPage>(p => p.Add(x => x.Topic, topic));

    [Fact]
    public void WithoutATopicTheIndexIsShownInTheUiLanguage()
    {
        Browser(browser: "en");
        var cut = Open();
        Assert.Equal("en", cut.Find("article.help").GetAttribute("lang"));
        Assert.Contains("Contents", cut.Markup);
        Browser(browser: "de");
        var german = Open();
        Assert.Equal("de", german.Find("article.help").GetAttribute("lang"));
        Assert.Contains("Inhalt", german.Markup);
    }

    [Fact]
    public void ChoosingALanguageSwitchesAndRemembersIt()
    {
        Browser(browser: "en");
        var cut = Open("index");
        cut.Find("#help-language").Change("de");
        Assert.Equal("de", cut.Find("article.help").GetAttribute("lang"));
        JSInterop.VerifyInvoke("studio.setHelpLang");
        Assert.Equal("de", JSInterop.Invocations["studio.setHelpLang"].Single().Arguments[0]);
        cut.Find("#help-language").Change("auto");
        Assert.Equal("en", cut.Find("article.help").GetAttribute("lang"));
    }

    [Fact]
    public void AStoredChoiceWinsOverTheUiLanguage()
    {
        Browser(stored: "de", browser: "en");
        Assert.Equal("de", Open("index").Find("article.help").GetAttribute("lang"));
    }

    [Theory]
    [InlineData("does/not/exist")]
    [InlineData("../../etc/passwd")]
    [InlineData("..%2f..%2fetc")]
    [InlineData("index/../index")]
    [InlineData("INDEX")]
    public void UnknownTopicShowsNotFoundAndALinkBack(string topic)
    {
        Browser();
        var cut = Open(topic);
        Assert.Contains("Topic not found", cut.Find("#help-missing").TextContent);
        Assert.Equal("help/index", cut.Find("#help-missing a").GetAttribute("href"));
    }

    [Fact]
    public void BackAndForwardUseTheHistory()
    {
        Browser();
        var cut = Open();
        cut.Find("#help-back").Click();
        cut.Find("#help-forward").Click();
        JSInterop.VerifyInvoke("studio.historyBack");
        JSInterop.VerifyInvoke("studio.historyForward");
    }

    [Fact]
    public void TheBodyHasNoScript()
    {
        Browser();
        Assert.DoesNotContain("<script", Open().Markup, StringComparison.OrdinalIgnoreCase);
    }

    // The layout icon needs the context of the application; the rig is the simulated engine.
    private async Task<IRenderedComponent<MainLayout>> LayoutAtAsync(string relativePath)
    {
        var rig = await EngineRig.CreateAsync();
        Services.AddLocalization().AddSingleton(new StudioContext(rig.Engine, new ActivityLog(), new StudioInfoView("http://127.0.0.1:8780/mcp", false, "x", rig.Dir, null), null, null));
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.GetRequiredService<NavigationManager>().NavigateTo(relativePath);
        return Render<MainLayout>();
    }

    [Theory]
    [InlineData("", "help/pages/live")]
    [InlineData("settings", "help/settings/general")]
    [InlineData("settings/mqtt/broker", "help/settings/mqtt")]
    [InlineData("recordings", "help/pages/recordings")]
    [InlineData("help/pages/live", "help/index")]
    public async Task TheLayoutIconPointsToTheTopicOfThePage(string path, string expected)
    {
        var cut = await LayoutAtAsync(path);
        Assert.Equal(expected, cut.Find("a.help-icon").GetAttribute("href"));
    }

    [Fact]
    public async Task TheLayoutIconFollowsTheNavigation()
    {
        var cut = await LayoutAtAsync("status");
        Assert.Equal("help/pages/status", cut.Find("a.help-icon").GetAttribute("href"));
        Services.GetRequiredService<NavigationManager>().NavigateTo("devices");
        cut.WaitForAssertion(() => Assert.Equal("help/pages/devices", cut.Find("a.help-icon").GetAttribute("href")));
    }
}
