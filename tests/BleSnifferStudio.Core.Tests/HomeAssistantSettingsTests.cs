// The Home Assistant keys of [mqtt]: defaults, file round trip, validation and the Settings page catalog.

using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Settings keys <c>ha_*</c> of the <c>[mqtt]</c> section.
/// </summary>
public sealed class HomeAssistantSettingsTests : IDisposable
{
    private static readonly Dictionary<string, string> TokenEnv = new() { ["BLE_SNIFFER_MCP_TOKEN"] = "tok" };
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-ha-cfg-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string text)
    {
        var path = Path.Combine(_dir, "cfg.toml");
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>
    /// Discovery is on and control is off unless the file says otherwise.
    /// </summary>
    [Fact]
    public void DefaultsAreDiscoveryOnControlOff()
    {
        var mqtt = SettingsLoader.Load(null, TokenEnv, workingDir: _dir).Mqtt;
        Assert.True(mqtt.HaDiscovery);
        Assert.False(mqtt.HaControl);
        Assert.Equal("homeassistant", mqtt.HaDiscoveryPrefix);
        Assert.Equal(10, mqtt.HaStateIntervalS);
        Assert.Equal("", mqtt.HaDeviceName);
    }

    /// <summary>
    /// All five keys are read from the file.
    /// </summary>
    [Fact]
    public void KeysAreReadFromTheFile()
    {
        var mqtt = SettingsLoader.Load(Write("[mqtt]\nha_discovery = false\nha_control = true\nha_discovery_prefix = \"ha/main\"\nha_state_interval_s = 60\nha_device_name = \"Lab sniffer\"\n"), TokenEnv).Mqtt;
        Assert.False(mqtt.HaDiscovery);
        Assert.True(mqtt.HaControl);
        Assert.Equal("ha/main", mqtt.HaDiscoveryPrefix);
        Assert.Equal(60, mqtt.HaStateIntervalS);
        Assert.Equal("Lab sniffer", mqtt.HaDeviceName);
    }

    /// <summary>
    /// Invalid values are refused with one clear text.
    /// </summary>
    [Theory]
    [InlineData("ha_discovery_prefix = \"\"", "ha_discovery_prefix")]
    [InlineData("ha_discovery_prefix = \"/ha\"", "ha_discovery_prefix")]
    [InlineData("ha_discovery_prefix = \"ha/\"", "ha_discovery_prefix")]
    [InlineData("ha_discovery_prefix = \"ha//x\"", "ha_discovery_prefix")]
    [InlineData("ha_discovery_prefix = \"ha/+\"", "ha_discovery_prefix")]
    [InlineData("ha_discovery_prefix = \"ha/#\"", "ha_discovery_prefix")]
    [InlineData("ha_discovery_prefix = \"home assistant\"", "ha_discovery_prefix")]
    [InlineData("ha_state_interval_s = 4", "ha_state_interval_s")]
    [InlineData("ha_state_interval_s = 3601", "ha_state_interval_s")]
    [InlineData("ha_device_name = \"line\\nbreak\"", "ha_device_name")]
    public void InvalidValuesAreRejected(string line, string key)
    {
        var ex = Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(Write("[mqtt]\n" + line + "\n"), TokenEnv));
        Assert.Contains(key, ex.Message);
    }

    /// <summary>
    /// A device name of 65 characters is too long, 64 is fine.
    /// </summary>
    [Fact]
    public void DeviceNameLengthIsLimited()
    {
        Assert.Equal(64, SettingsLoader.Load(Write($"[mqtt]\nha_device_name = \"{new string('x', 64)}\"\n"), TokenEnv).Mqtt.HaDeviceName.Length);
        Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(Write($"[mqtt]\nha_device_name = \"{new string('x', 65)}\"\n"), TokenEnv));
    }

    /// <summary>
    /// The five keys are on the Settings page (own card, applied at once) and the writer stores them in [mqtt], not in [mqtt.limits].
    /// </summary>
    [Fact]
    public void KeysAreInTheCatalogAndTheWriterKeepsThemInMqtt()
    {
        var fields = SettingsCatalog.Fields.Where(f => f.Key.StartsWith("ha_", StringComparison.Ordinal)).ToList();
        Assert.Equal(5, fields.Count);
        Assert.All(fields, f => Assert.Equal((SettingsCatalog.TopicHomeAssistant, ApplyMode.Immediate, "mqtt"), (f.Topic, f.Apply, f.Section)));
        Assert.Equal(["ha_discovery", "ha_control"], fields.Where(f => !f.Advanced).Select(f => f.Key));

        var path = Path.Combine(_dir, "out.toml");
        ConfigFileWriter.SaveSections(path, new System.Text.Json.Nodes.JsonObject
        {
            ["mqtt"] = new System.Text.Json.Nodes.JsonObject { ["ha_control"] = true, ["ha_state_interval_s"] = 30 },
        });
        var back = SettingsLoader.Load(path, TokenEnv).Mqtt;
        Assert.True(back.HaControl);
        Assert.Equal(30, back.HaStateIntervalS);
        Assert.DoesNotContain("limits", File.ReadAllText(path));
    }
}
