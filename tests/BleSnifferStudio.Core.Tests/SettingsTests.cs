// Tests of the configuration loader: precedence, unknown keys, secret rules, token file (ported from Python).

using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Settings loading with temporary config files.
/// </summary>
public sealed class SettingsTests : IDisposable
{
    private static readonly Dictionary<string, string> TokenEnv = new() { ["BLE_SNIFFER_MCP_TOKEN"] = "tok" };
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-cfg-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string text, string name = "cfg.toml")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>
    /// The dissection is on by default and the [dissect] section can switch it off.
    /// </summary>
    [Fact]
    public void DissectSectionControlsTheDissection()
    {
        Assert.True(SettingsLoader.Load(null, TokenEnv, workingDir: _dir).Dissect.Enabled);
        var off = SettingsLoader.Load(Write("[dissect]\nenabled = false\n"), TokenEnv);
        Assert.False(off.Dissect.Enabled);
        Assert.False(SettingsLoader.Load(null, TokenEnv, workingDir: _dir).Dissect.MqttDecoded); // decoded MQTT topics are opt-in
        Assert.True(SettingsLoader.Load(Write("[dissect]\nmqtt_decoded = true\n"), TokenEnv).Dissect.MqttDecoded);
    }

    /// <summary>
    /// Defaults: loopback 8780, MQTT off, token from the environment.
    /// </summary>
    [Fact]
    public void Defaults()
    {
        var s = SettingsLoader.Load(null, TokenEnv, workingDir: _dir);
        Assert.Equal(("127.0.0.1", 8780, true), (s.Mcp.Host, s.Mcp.Port, s.Mcp.Enabled));
        Assert.True(s.Sniffer.Autostart);
        Assert.Equal(20000, s.Sniffer.BufferFrames);
        Assert.Equal(["2FE3:0100"], s.Sniffer.UsbIds);
        Assert.False(s.Mqtt.Enabled);
        Assert.Equal(1883, s.Mqtt.Port);
        Assert.Equal("ble-sniffer", s.Mqtt.Prefix);
        Assert.Equal($"ble-sniffer-{s.Mqtt.Id}", s.Mqtt.ClientId);
        Assert.Equal("tok", s.McpToken);
        Assert.True(s.Web.Enabled);
    }

    /// <summary>
    /// Command line beats environment beats file beats default.
    /// </summary>
    [Fact]
    public void Precedence()
    {
        var path = Write("[mcp]\nport = 9001\n[mqtt]\nusername = \"file-user\"\nhost = \"file-host\"\n");
        var env = new Dictionary<string, string>(TokenEnv) { ["BLE_SNIFFER_MQTT_USER"] = "env-user" };
        var s = SettingsLoader.Load(path, env, x => x.Mcp.Port = 9002);
        Assert.Equal(9002, s.Mcp.Port);
        Assert.Equal("env-user", s.Mqtt.Username);
        Assert.Equal("file-host", s.Mqtt.Host);
        Assert.Equal(9001, SettingsLoader.Load(path, TokenEnv).Mcp.Port);
        Assert.Equal("file-user", SettingsLoader.Load(path, TokenEnv).Mqtt.Username);
    }

    /// <summary>
    /// A complete file with all sections, nested tables and relative paths.
    /// </summary>
    [Fact]
    public void FullFile()
    {
        var path = Write("""
            [sniffer]
            port = "COM7"
            buffer_frames = 5000
            record_dir = "rec"
            [sniffer.initial]
            mode = "ble"
            dwell_ms = 100
            [mqtt]
            enabled = true
            tls = true
            id = "Test PC"
            [mqtt.limits]
            max_per_topic_per_s = 3
            filter = { crc_ok = true }
            [log]
            level = "debug"
            [web]
            enabled = false
            """);
        var s = SettingsLoader.Load(path, TokenEnv);
        Assert.Equal("COM7", s.Sniffer.Port);
        Assert.Equal("""{"mode":"ble","dwell_ms":100}""", s.Sniffer.Initial.ToJsonString());
        Assert.Equal(Path.Combine(_dir, "rec"), s.Sniffer.RecordDir);
        Assert.Equal((8883, "test-pc", 3), (s.Mqtt.Port, s.Mqtt.Id, s.Mqtt.MaxPerTopicPerS));
        Assert.Equal("""{"crc_ok":true}""", s.Mqtt.Filter.ToJsonString());
        Assert.False(s.Web.Enabled);
    }

    /// <summary>
    /// The firmware options are off by default (no pre-releases, no network at start) and can be set in the file.
    /// </summary>
    [Fact]
    public void FirmwareOptionsDefaultToOffAndLoadFromTheFile()
    {
        var defaults = SettingsLoader.Load(Write(""), TokenEnv);
        Assert.False(defaults.Firmware.Prereleases);
        Assert.False(defaults.Firmware.CheckOnStart);
        var set = SettingsLoader.Load(Write("[firmware]\nprereleases = true\ncheck_on_start = true\n"), TokenEnv);
        Assert.True(set.Firmware.Prereleases);
        Assert.True(set.Firmware.CheckOnStart);
    }

    /// <summary>
    /// Typos, secrets, wrong types and out-of-range values are rejected with a helpful message.
    /// </summary>
    [Theory]
    [InlineData("[mcp]\nprot = 1\n", "unknown key 'prot'")]
    [InlineData("[bogus]\nx = 1\n", "unknown section")]
    [InlineData("[mcp]\ntoken = \"abc\"\n", "BLE_SNIFFER_MCP_TOKEN")]
    [InlineData("[mqtt]\npassword = \"abc\"\n", "BLE_SNIFFER_MQTT_PASSWORD")]
    [InlineData("[mcp]\nport = \"x\"\n", "expected int")]
    [InlineData("[mcp]\nport = true\n", "expected int")]
    [InlineData("[sniffer]\nbuffer_frames = 5\n", "buffer_frames")]
    [InlineData("[sniffer.initial]\ndwell_ms = 99999\n", "dwell_ms")]
    [InlineData("[sniffer.initial]\nbogus = 1\n", "unknown configuration key")]
    [InlineData("[mqtt.limits]\nfilter = { nope = 1 }\n", "unknown filter key")]
    [InlineData("[log]\nlevel = \"LOUD\"\n", "level")]
    [InlineData("[mqtt]\nkeepalive = 0\n", "keepalive")]
    [InlineData("[mqtt]\ntls = true\ncafile = \"/nonexistent/ca.pem\"\n", "cafile")]
    [InlineData("[web]\nenabled = 1\n", "expected bool")]
    [InlineData("[firmware]\nprereleases = \"yes\"\n", "expected bool")]
    [InlineData("[firmware]\nautoflash = true\n", "unknown key 'autoflash'")]
    [InlineData("not toml at all [", "cfg.toml")]
    public void InvalidFiles(string text, string fragment)
    {
        var ex = Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(Write(text), TokenEnv));
        Assert.Contains(fragment, ex.Message);
    }

    /// <summary>
    /// A missing explicit file is an error.
    /// </summary>
    [Fact]
    public void MissingFileIsAnError()
    {
        var ex = Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(Path.Combine(_dir, "nope.toml"), TokenEnv));
        Assert.Contains("cannot read", ex.Message);
    }

    /// <summary>
    /// The MQTT password only comes from the environment.
    /// </summary>
    [Fact]
    public void MqttPasswordOnlyFromEnvironment()
    {
        var env = new Dictionary<string, string>(TokenEnv) { ["BLE_SNIFFER_MQTT_PASSWORD"] = "pw" };
        Assert.Equal("pw", SettingsLoader.Load(Write("[mqtt]\nenabled = true\n"), env).Mqtt.Password);
    }

    /// <summary>
    /// The CA file is checked at startup (relative to the config file); a missing file is not an MQTT problem at run time.
    /// </summary>
    [Fact]
    public void MqttCafileIsCheckedAndResolvedAgainstTheConfigFile()
    {
        File.WriteAllText(Path.Combine(_dir, "ca.pem"), "x");
        var s = SettingsLoader.Load(Write("[mqtt]\ntls = true\ncafile = \"ca.pem\"\n"), TokenEnv);
        Assert.Equal(Path.Combine(_dir, "ca.pem"), s.Mqtt.Cafile);
        // without TLS (or with insecure) the setting is not used and not checked
        Assert.Equal("nope.pem", SettingsLoader.Load(Write("[mqtt]\ncafile = \"nope.pem\"\n", "plain.toml"), TokenEnv).Mqtt.Cafile);
    }

    /// <summary>
    /// The stored token is only used when neither the environment nor token_file has one; the source says which one won.
    /// </summary>
    [Fact]
    public void StoredTokenIsOnlyAFallback()
    {
        var none = new Dictionary<string, string>();
        var store = new TokenStore(Path.Combine(_dir, "data"));
        Assert.Null(store.Read()); // nothing created before it is needed
        var stored = SettingsLoader.Load(Write(""), none, tokenStore: store);
        Assert.Equal((TokenSource.Stored, store.Read()), (stored.TokenSource, stored.McpToken));
        Assert.Contains(store.Path, stored.TokenOrigin);
        var env = SettingsLoader.Load(Write(""), TokenEnv, tokenStore: store);
        Assert.Equal((TokenSource.Environment, "tok"), (env.TokenSource, env.McpToken));
        Assert.DoesNotContain("tok", env.TokenOrigin.Replace("BLE_SNIFFER_MCP_TOKEN", "")); // the origin never contains the value
        File.WriteAllText(Path.Combine(_dir, "tok.txt"), "file-token\n");
        var withFile = SettingsLoader.Load(Write("[mcp]\ntoken_file = \"tok.txt\"\n", "tf.toml"), none, tokenStore: store);
        Assert.Equal((TokenSource.File, "file-token"), (withFile.TokenSource, withFile.McpToken));
        // MCP off or --no-auth: nothing to protect, no token is created
        var fresh = new TokenStore(Path.Combine(_dir, "data2"));
        Assert.Null(SettingsLoader.Load(Write("[mcp]\nenabled = false\n", "off.toml"), none, tokenStore: fresh).McpToken);
        var noAuth = SettingsLoader.Load(Write(""), none, noAuth: true, tokenStore: fresh);
        Assert.Equal((null, TokenSource.None), (noAuth.McpToken, noAuth.TokenSource));
        Assert.Null(fresh.Read());
    }

    /// <summary>
    /// Relative paths do not depend on the working directory: they follow the config file, or the data directory without one.
    /// </summary>
    [Fact]
    public void PathsAreIndependentOfTheWorkingDirectory()
    {
        var env = new Dictionary<string, string>(TokenEnv) { ["XDG_CONFIG_HOME"] = Path.Combine(_dir, "xdg") };
        var s = SettingsLoader.Load(null, env, workingDir: Path.Combine(_dir, "empty"));
        var data = Path.Combine(_dir, "xdg", "ble-sniffer-studio");
        Assert.Equal((data, Path.Combine(data, "recordings"), null), (s.DataDir, s.Sniffer.RecordDir, s.ConfigFile));
        var cli = SettingsLoader.Load(null, env, x => x.Sniffer.RecordDir = "rel", workingDir: Path.Combine(_dir, "empty"));
        Assert.Equal(Path.GetFullPath("rel"), cli.Sniffer.RecordDir); // an explicit command line value is the caller's directory
    }

    /// <summary>
    /// Token rules: required unless --no-auth on loopback; MCP off needs none.
    /// </summary>
    [Fact]
    public void TokenRules()
    {
        var path = Write("");
        Assert.Contains("no MCP token", Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(path, new Dictionary<string, string>())).Message);
        Assert.Null(SettingsLoader.Load(path, new Dictionary<string, string>(), noAuth: true).McpToken);
        var lan = Write("[mcp]\nhost = \"0.0.0.0\"\n", "lan.toml");
        Assert.Contains("loopback", Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(lan, new Dictionary<string, string>(), noAuth: true)).Message);
        Assert.Contains("loopback", Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(lan, TokenEnv, noAuth: true)).Message);
        Assert.Null(SettingsLoader.Load(Write("[mcp]\nenabled = false\n", "off.toml"), new Dictionary<string, string>()).McpToken);
    }

    /// <summary>
    /// The token file is relative to the config file; the environment wins.
    /// </summary>
    [Fact]
    public void TokenFileRelativeToConfigAndEnvWins()
    {
        File.WriteAllText(Path.Combine(_dir, "mcp-token.txt"), "  from-file\n");
        var path = Write("[mcp]\ntoken_file = \"mcp-token.txt\"\n");
        Assert.Equal("from-file", SettingsLoader.Load(path, new Dictionary<string, string>()).McpToken);
        Assert.Equal("tok", SettingsLoader.Load(path, TokenEnv).McpToken);
        var missing = Write("[mcp]\ntoken_file = \"missing.txt\"\n", "b.toml");
        Assert.Contains("token_file", Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(missing, new Dictionary<string, string>())).Message);
    }

    /// <summary>
    /// The lookup chain: environment variable first, then the file in the working directory.
    /// </summary>
    [Fact]
    public void LookupChain()
    {
        Write("[mcp]\nport = 7777\n", "ble-sniffer-studio.toml");
        Assert.Equal(7777, SettingsLoader.Load(null, TokenEnv, workingDir: _dir).Mcp.Port);
        var other = Write("[mcp]\nport = 6666\n", "other.toml");
        var env = new Dictionary<string, string>(TokenEnv) { ["BLE_SNIFFER_CONFIG"] = other };
        Assert.Equal(6666, SettingsLoader.Load(null, env, workingDir: _dir).Mcp.Port);
    }

    /// <summary>
    /// A file written for the Python bridge (without [web]) loads unchanged.
    /// </summary>
    [Fact]
    public void PythonBridgeFileLoads()
    {
        var path = Write("""
            [sniffer]
            autostart = true
            usb_ids = ["2FE3:0100"]
            [mcp]
            port = 8765
            max_wait_s = 60
            [mqtt]
            enabled = false
            [mqtt.limits]
            filter = {}
            adv_dedupe_ms = 500
            """);
        var s = SettingsLoader.Load(path, TokenEnv);
        Assert.Equal((8765, 60.0, 500), (s.Mcp.Port, s.Mcp.MaxWaitS, s.Mqtt.AdvDedupeMs));
    }

    /// <summary>
    /// The shipped example file must load without errors and reproduce the documented defaults.
    /// </summary>
    [Fact]
    public void ExampleConfigLoads()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "config.example.toml")))
        {
            dir = dir.Parent;
        }

        var settings = SettingsLoader.Load(Path.Combine(dir!.FullName, "config.example.toml"), TokenEnv);
        Assert.Equal(8780, settings.Mcp.Port);
        Assert.True(settings.Web.Enabled);
        Assert.False(settings.Mqtt.Enabled);
        Assert.Equal(1883, settings.Mqtt.Port);
        Assert.Equal("ble", settings.Sniffer.Initial["mode"]!.GetValue<string>());
    }

    /// <summary>
    /// Saving the startup configuration keeps the other settings, rewrites only [sniffer.initial] and writes a .bak copy.
    /// </summary>
    [Fact]
    public void SaveInitialKeepsOtherSettingsAndWritesBackup()
    {
        var original = "# my comment\n[mcp]\nport = 9001\n[mqtt]\nenabled = true\nhost = \"broker.example\"\n[mqtt.limits]\nfilter = { crc_ok = true }\n";
        var path = Write(original);
        var backup = ConfigFileWriter.SaveInitial(path, new System.Text.Json.Nodes.JsonObject { ["mode"] = "ble", ["dwell_ms"] = 200, ["follow"] = "off", ["only_advertising"] = true });
        Assert.Equal(path + ".bak", backup);
        Assert.Equal(original, File.ReadAllText(backup!));
        var reloaded = SettingsLoader.Load(path, TokenEnv);
        Assert.Equal(9001, reloaded.Mcp.Port);
        Assert.True(reloaded.Mqtt.Enabled);
        Assert.Equal("broker.example", reloaded.Mqtt.Host);
        Assert.True(reloaded.Mqtt.Filter["crc_ok"]!.GetValue<bool>());
        Assert.Equal(200L, reloaded.Sniffer.Initial["dwell_ms"]!.GetValue<long>());
        Assert.True(reloaded.Sniffer.Initial["only_advertising"]!.GetValue<bool>());
    }

    /// <summary>
    /// A file that does not exist yet is created without a backup.
    /// </summary>
    [Fact]
    public void SaveInitialCreatesMissingFile()
    {
        var path = Path.Combine(_dir, "new.toml");
        Assert.Null(ConfigFileWriter.SaveInitial(path, new System.Text.Json.Nodes.JsonObject { ["mode"] = "xn297l", ["channels"] = "2,26,80" }));
        Assert.Equal("xn297l", SettingsLoader.Load(path, TokenEnv).Sniffer.Initial["mode"]!.GetValue<string>());
        Assert.False(File.Exists(path + ".bak"));
    }
}
