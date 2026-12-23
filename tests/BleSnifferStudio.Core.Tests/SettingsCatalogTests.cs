// The Settings page must offer every key of the config file; and the writer that saves the page's changes.

using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Coverage of the settings model by the catalog and behaviour of <see cref="ConfigFileWriter.SaveSections"/>.
/// </summary>
public sealed class SettingsCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-cat-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    private static string Snake(string name) => Regex.Replace(name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();

    /// <summary>
    /// Every property of the section classes of the settings model is a catalog field or an explicit exception, so
    /// that a key added later cannot be forgotten on the page.
    /// </summary>
    [Fact]
    public void EveryModelKeyIsOnThePageOrAnException()
    {
        var sections = new Dictionary<string, Type>
        {
            ["sniffer"] = typeof(SnifferSettings), ["mcp"] = typeof(McpSettings), ["mqtt"] = typeof(MqttSettings),
            ["log"] = typeof(LogSettings), ["web"] = typeof(WebSettings), ["dissect"] = typeof(DissectSettings),
            ["firmware"] = typeof(FirmwareSettings),
        };
        var ids = SettingsCatalog.Fields.Select(f => f.Id).ToHashSet();
        foreach (var (section, type) in sections)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var id = $"{section}.{Snake(property.Name)}";
                Assert.True(ids.Contains(id) || SettingsCatalog.Exceptions.Contains(id), $"{id} is neither on the Settings page nor in SettingsCatalog.Exceptions");
            }
        }
    }

    /// <summary>
    /// Every key the loader accepts is a catalog field or an exception, and the catalog names no key the loader rejects.
    /// </summary>
    [Fact]
    public void CatalogAndLoaderKnowTheSameKeys()
    {
        var loader = SettingsLoader.KnownKeys.SelectMany(s => s.Value.Select(k => $"{s.Key}.{k}")).ToHashSet();
        var catalog = SettingsCatalog.Fields.Select(f => f.Id).ToHashSet();
        Assert.Empty(loader.Except(catalog).Except(SettingsCatalog.Exceptions.Where(e => loader.Contains(e))));
        Assert.Empty(catalog.Except(loader));
        Assert.Equal(catalog.Count, SettingsCatalog.Fields.Count); // no field twice
    }

    /// <summary>
    /// The catalog getters read the values of a default settings object (the page can show them all).
    /// </summary>
    [Fact]
    public void GettersWorkOnDefaults()
    {
        var settings = new Settings();
        Assert.All(SettingsCatalog.Fields, f => _ = f.Get(settings));
        Assert.Equal(20000, (int)SettingsCatalog.Fields.Single(f => f.Id == "sniffer.buffer_frames").Get(settings)!);
    }

    /// <summary>
    /// A save keeps other sections, writes a backup, removes keys on null, writes the limits table and creates a missing
    /// folder and file; no temp file is left.
    /// </summary>
    [Fact]
    public void SaveSectionsMergesAndBacksUp()
    {
        var path = Path.Combine(_dir, "new", "config.toml");
        Assert.Null(ConfigFileWriter.SaveSections(path, new JsonObject { ["mqtt"] = new JsonObject { ["host"] = "broker", ["max_total_per_s"] = 5 } }));
        var backup = ConfigFileWriter.SaveSections(path, new JsonObject
        {
            ["sniffer"] = new JsonObject { ["port"] = "COM7" }, ["mqtt"] = new JsonObject { ["host"] = null, ["adv_dedupe_ms"] = 0 },
        });
        Assert.Equal(path + ".bak", backup);
        Assert.Contains("max_total_per_s = 5", File.ReadAllText(backup!));
        var data = SettingsLoader.ReadFile(path);
        Assert.Equal("COM7", data["sniffer"]!["port"]!.GetValue<string>());
        Assert.Null(data["mqtt"]!["host"]); // removed
        Assert.Equal(5, (long)data["mqtt"]!["limits"]!["max_total_per_s"]!);
        Assert.Equal(0, (long)data["mqtt"]!["limits"]!["adv_dedupe_ms"]!);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        Assert.Equal("COM7", SettingsLoader.Build(data, path, _dir).Sniffer.Port); // the result is a valid config
    }

    /// <summary>
    /// A flat limit key of an older file moves into the table; secrets are refused.
    /// </summary>
    [Fact]
    public void SaveSectionsMovesFlatLimitsAndRefusesSecrets()
    {
        var path = Path.Combine(_dir, "c.toml");
        File.WriteAllText(path, "[mqtt]\nqueue_size = 10\n");
        ConfigFileWriter.SaveSections(path, new JsonObject { ["mqtt"] = new JsonObject { ["queue_size"] = 20 } });
        var mqtt = SettingsLoader.ReadFile(path)["mqtt"]!;
        Assert.Null(mqtt["queue_size"]);
        Assert.Equal(20, (long)mqtt["limits"]!["queue_size"]!);
        Assert.Throws<ArgumentException>(() => ConfigFileWriter.SaveSections(path, new JsonObject { ["mcp"] = new JsonObject { ["token"] = "x" } }));
        Assert.Throws<ArgumentException>(() => ConfigFileWriter.SaveSections(path, new JsonObject { ["mqtt"] = new JsonObject { ["password"] = "x" } }));
        Assert.DoesNotContain("password", File.ReadAllText(path));
    }
}
