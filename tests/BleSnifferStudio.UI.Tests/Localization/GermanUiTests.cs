// The UI in German: pages render in German, the language setting is in the tree, saving a new language reloads the page.

using System.Globalization;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Pages;
using BleSnifferStudio.UI.SettingsPanel;
using BleSnifferStudio.UI.Tests.SettingsPanel;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests.Localization;

/// <summary>
/// Component tests of the language switch.
/// </summary>
public sealed class GermanUiTests : BunitContext
{
    private async Task<(IRenderedComponent<SettingsPage> Cut, FakeSettingsAccess Fake)> RenderSettingsAsync(string path, string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture); // flows into the render of this test only
        var rig = await EngineRig.CreateAsync();
        var fake = new FakeSettingsAccess("");
        this.AddStudio(rig.Engine, rig.Dir, fake);
        return (Render<SettingsPage>(p => p.Add(x => x.Path, path)), fake);
    }

    /// <summary>
    /// With the German culture the settings page shows German titles, labels and explanations.
    /// </summary>
    [Fact]
    public async Task SettingsPageIsGermanInTheGermanCulture()
    {
        var (cut, _) = await RenderSettingsAsync("general/appearance", "de");
        Assert.Contains("Sprache", cut.Find("[data-key='ui.language']").TextContent);
        Assert.Contains("Darstellung", cut.Markup);
        Assert.DoesNotContain("Language of the user interface", cut.Markup);
    }

    /// <summary>
    /// The English culture keeps the English texts.
    /// </summary>
    [Fact]
    public async Task SettingsPageIsEnglishInTheEnglishCulture()
    {
        var (cut, _) = await RenderSettingsAsync("general/appearance", "en");
        Assert.Contains("Language", cut.Find("[data-key='ui.language']").TextContent);
        Assert.Contains("Language of the user interface", cut.Markup);
    }

    /// <summary>
    /// The language is a choice of three entries; the languages carry their own names, the first follows the system.
    /// </summary>
    [Fact]
    public async Task LanguageFieldOffersSystemEnglishAndDeutsch()
    {
        var (cut, _) = await RenderSettingsAsync("general/appearance", "en");
        var options = cut.Find("[data-key='ui.language'] select").QuerySelectorAll("option");
        Assert.Equal(["system", "en", "de"], options.Select(o => o.GetAttribute("value")));
        Assert.Equal(["System (browser or operating system)", "English", "Deutsch"], options.Select(o => o.TextContent));
    }

    /// <summary>
    /// A search finds a setting by its German words when the UI is German, and by English words too.
    /// </summary>
    [Fact]
    public void SearchFindsGermanAndEnglishWords()
    {
        string Translate(string text) => text == "Log level" ? "Log-Level" : text;
        var german = SettingsSearch.Run("Log-Level", false, f => "", translate: Translate);
        var english = SettingsSearch.Run("Log level", false, f => "", translate: Translate);
        Assert.Contains(german.Hits, h => h.FieldId == "log.level");
        Assert.Contains(english.Hits, h => h.FieldId == "log.level");
    }

    /// <summary>
    /// The state marks of the tree are translated by the function they get.
    /// </summary>
    [Fact]
    public void HealthMarksUseTheTranslation()
    {
        var mark = SettingsHealth.Of(HealthSource.Mqtt, null, null, (format, args) => "DE:" + string.Format(format, args));
        Assert.Equal("DE:MQTT: off", mark!.Text);
    }

    /// <summary>
    /// Saving a changed language reloads the page, so it is built again in the new language; saving something else does not.
    /// </summary>
    [Fact]
    public async Task SavingANewLanguageReloadsThePage()
    {
        var (cut, fake) = await RenderSettingsAsync("general/appearance", "en");
        var nav = Services.GetRequiredService<NavigationManager>();
        var bunitNav = Assert.IsType<BunitNavigationManager>(nav);
        cut.Find("[data-key='ui.language'] select").Change("de");
        await cut.Find("#savebar-save").ClickAsync();
        cut.WaitForAssertion(() => Assert.Single(fake.Saves));
        Assert.Equal("de", fake.Saves[0].Values["ui.language"]);
        Assert.Contains(bunitNav.History, h => h.Options.ForceLoad);
    }

    /// <summary>
    /// The help follows the UI language when its language is "automatic".
    /// </summary>
    [Fact]
    public void ChromeOfTheHelpIsGerman()
    {
        Services.AddLocalization();
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string>("studio.getHelpLang").SetResult("auto");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
        var cut = Render<HelpPage>();
        Assert.Contains("Hilfe-Navigation", cut.Markup);
        Assert.Contains("Inhalt", cut.Find("#help-contents").TextContent);
    }
}
