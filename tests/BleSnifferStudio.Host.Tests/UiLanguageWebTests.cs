// The language of the web UI: the setting wins, "system" follows the Accept-Language header of the browser.

using Xunit;

namespace BleSnifferStudio.Host.Tests;

/// <summary>
/// Request localization of the browser UI. The page is not prerendered, so the visible proof of the culture is the lang attribute
/// of the document; the texts of the circuit are covered by the component tests and by the browser smoke test.
/// </summary>
public sealed class UiLanguageWebTests
{
    private static async Task<string> PageAsync(string setting, string? acceptLanguage)
    {
        await using var rig = await HostRig.StartAsync(noAuth: true, web: true, tweak: s => s.Ui.Language = setting);
        using var http = new HttpClient { BaseAddress = rig.Http.BaseAddress };
        if (acceptLanguage is not null)
        {
            http.DefaultRequestHeaders.AcceptLanguage.ParseAdd(acceptLanguage);
        }

        return await http.GetStringAsync("/status");
    }

    /// <summary>
    /// "system" with a German browser gives a German page and html lang="de".
    /// </summary>
    [Fact]
    public async Task SystemFollowsAGermanBrowser()
    {
        var html = await PageAsync("system", "de-DE,de;q=0.9,en;q=0.5");
        Assert.Contains("<html lang=\"de\">", html);
    }

    /// <summary>
    /// "system" with any other browser language gives English.
    /// </summary>
    [Fact]
    public async Task SystemFallsBackToEnglish()
    {
        var html = await PageAsync("system", "fr-FR,fr;q=0.9");
        Assert.Contains("<html lang=\"en\">", html);
    }

    /// <summary>
    /// A fixed language ignores the browser, both ways.
    /// </summary>
    [Theory]
    [InlineData("en", "de-DE")]
    [InlineData("de", "en-US")]
    public async Task TheSettingWinsOverTheBrowser(string setting, string browser) =>
        Assert.Contains($"<html lang=\"{setting}\">", await PageAsync(setting, browser));
}
