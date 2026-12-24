// The [ui] language setting: defaults, file round trip, validation, the catalog field and the language rules.

using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// <c>[ui] language</c> and <see cref="UiLanguage"/>.
/// </summary>
public sealed class UiLanguageTests : IDisposable
{
    private static readonly Dictionary<string, string> TokenEnv = new() { ["BLE_SNIFFER_MCP_TOKEN"] = "tok" };
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-ui-cfg-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string text)
    {
        var path = Path.Combine(_dir, "cfg.toml");
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>
    /// Old config files have no [ui] section: the language follows the system.
    /// </summary>
    [Fact]
    public void DefaultFollowsTheSystem() =>
        Assert.Equal("system", SettingsLoader.Load(null, TokenEnv, workingDir: _dir).Ui.Language);

    /// <summary>
    /// The three values load; the case does not matter.
    /// </summary>
    [Theory]
    [InlineData("de", "de")]
    [InlineData("EN", "en")]
    [InlineData("System", "system")]
    public void ValuesLoadFromTheFile(string written, string expected) =>
        Assert.Equal(expected, SettingsLoader.Load(Write($"[ui]\nlanguage = \"{written}\"\n"), TokenEnv).Ui.Language);

    /// <summary>
    /// Any other language is refused with the allowed values (only English and German exist).
    /// </summary>
    [Fact]
    public void OtherLanguagesAreRefused()
    {
        var error = Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(Write("[ui]\nlanguage = \"fr\"\n"), TokenEnv));
        Assert.Contains("system, en, de", error.Message);
    }

    /// <summary>
    /// A misspelled key of the new section is reported like in every other section.
    /// </summary>
    [Fact]
    public void UnknownKeyOfTheSectionIsRefused() =>
        Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(Write("[ui]\nlang = \"de\"\n"), TokenEnv));

    /// <summary>
    /// The Settings page learns the language from the catalog: a choice that applies without a restart, under Appearance.
    /// </summary>
    [Fact]
    public void CatalogFieldIsAnImmediateChoiceUnderAppearance()
    {
        var field = Assert.Single(SettingsCatalog.Fields, f => f.Id == "ui.language");
        Assert.Equal(FieldKind.Choice, field.Kind);
        Assert.Equal(ApplyMode.Immediate, field.Apply);
        Assert.Equal(SettingsCatalog.TopicAppearance, field.Topic);
        Assert.Equal(["system", "en", "de"], field.Choices!);
        Assert.Equal("system", field.Get(new Settings())!.ToString());
    }

    /// <summary>
    /// A fixed language wins over everything; "system" takes the first supported language of the list.
    /// </summary>
    [Theory]
    [InlineData("de", "en-US", "de")]
    [InlineData("en", "de-DE", "en")]
    [InlineData("system", "de-AT", "de")]
    [InlineData("system", "fr-FR,de;q=0.5", "de")]
    [InlineData("system", "fr-FR", "en")]
    [InlineData("system", "", "en")]
    [InlineData(null, "de_DE", "de")]
    public void ResolveFollowsTheRules(string? setting, string preferredCsv, string expected)
    {
        var preferred = preferredCsv.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected, UiLanguage.Resolve(setting, preferred));
    }

    /// <summary>
    /// Apply sets the default UI culture of the process; it is put back so that other tests are not affected.
    /// </summary>
    [Fact]
    public void ApplySetsTheDefaultUiCulture()
    {
        var before = System.Globalization.CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            UiLanguage.Apply("de");
            Assert.Equal("de", System.Globalization.CultureInfo.DefaultThreadCurrentUICulture!.Name);
            UiLanguage.Apply("en");
            Assert.Equal("en", System.Globalization.CultureInfo.DefaultThreadCurrentUICulture!.Name);
        }
        finally
        {
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = before;
        }
    }
}
