// Configuration loader: TOML file + environment + command line, validated before anything starts (port of config.py).
//
// Precedence (highest first): command line, environment, TOML file, defaults. Unknown keys are an error (typo guard).
// Secrets never live in the file: the MCP token comes from the environment (BLE_SNIFFER_MCP_TOKEN), a token_file or the
// stored token of the application (TokenStore),
// the MQTT password only from BLE_SNIFFER_MQTT_PASSWORD; a token / password key in the TOML is rejected.
//
// File lookup when no path is given: $BLE_SNIFFER_CONFIG, ./ble-sniffer-studio.toml,
// <data dir>/config.toml (see StudioPaths: %APPDATA%\ble-sniffer-studio, Linux/macOS ~/.config/ble-sniffer-studio).

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using BleSnifferStudio.Storage;
using Tomlyn;
using Tomlyn.Model;

namespace BleSnifferStudio.Config;

/// <summary>
/// The configuration is invalid (exit code 2).
/// </summary>
public sealed class ConfigFileException(string message) : Exception(message);

/// <summary>
/// Loads and validates <see cref="Settings"/>.
/// </summary>
public static class SettingsLoader
{
    /// <summary>
    /// Default MCP / web port (8765 belongs to the BrickController2 MCP server).
    /// </summary>
    public const int DefaultMcpPort = 8780;

    /// <summary>
    /// Environment variable naming the config file.
    /// </summary>
    public const string EnvConfig = "BLE_SNIFFER_CONFIG";

    /// <summary>
    /// Environment variable holding the MCP bearer token.
    /// </summary>
    public const string EnvMcpToken = "BLE_SNIFFER_MCP_TOKEN";

    /// <summary>
    /// Environment variable holding the MQTT user name.
    /// </summary>
    public const string EnvMqttUser = "BLE_SNIFFER_MQTT_USER";

    /// <summary>
    /// Environment variable holding the MQTT password.
    /// </summary>
    public const string EnvMqttPassword = "BLE_SNIFFER_MQTT_PASSWORD";

    /// <summary>
    /// File name looked up in the working directory.
    /// </summary>
    public const string ConfigFileName = "ble-sniffer-studio.toml";

    private static readonly string[] LogLevels = ["DEBUG", "INFO", "WARNING", "ERROR"];
    private static readonly string[] LoopbackHosts = ["127.0.0.1", "localhost", "::1"];

    // Value kinds of the file; names are the Python type names used in error messages.
    private enum Kind { Str, Int, Float, Bool, List, Dict }

    private static string KindName(Kind kind) => kind.ToString().ToLowerInvariant();

    // One section: key -> (kind, setter).
    private sealed class Section<T>(string name)
    {
        public string Name { get; } = name;
        public Dictionary<string, (Kind Kind, Action<T, JsonNode> Set)> Keys { get; } = [];

        public Section<T> Add(string key, Kind kind, Action<T, JsonNode> set)
        {
            Keys[key] = (kind, set);
            return this;
        }
    }

    private static string Text(JsonNode n) => n.GetValue<string>();

    private static readonly Section<SnifferSettings> SnifferSection = new Section<SnifferSettings>("sniffer")
        .Add("port", Kind.Str, (s, v) => s.Port = Text(v))
        .Add("usb_ids", Kind.List, (s, v) => s.UsbIds = v.AsArray().Select(i => i?.ToString() ?? "").ToList())
        .Add("autostart", Kind.Bool, (s, v) => s.Autostart = v.GetValue<bool>())
        .Add("buffer_frames", Kind.Int, (s, v) => s.BufferFrames = (int)Json.AsLong(v))
        .Add("record_dir", Kind.Str, (s, v) => s.RecordDir = Text(v))
        .Add("initial", Kind.Dict, (s, v) => s.Initial = v.AsObject())
        .Add("dedupe_window_ms", Kind.Int, (s, v) => s.DedupeWindowMs = (int)Json.AsLong(v))
        .Add("dongle", Kind.List, (s, v) => s.Dongles = ParseDongles(v.AsArray()));

    // One [[sniffer.dongle]] table: key -> (kind, setter).
    private static readonly Section<DongleSettings> DongleSection = new Section<DongleSettings>("sniffer.dongle")
        .Add("id", Kind.Str, (s, v) => s.Id = Text(v))
        .Add("label", Kind.Str, (s, v) => s.Label = Text(v))
        .Add("serial", Kind.Str, (s, v) => s.Serial = Text(v))
        .Add("port", Kind.Str, (s, v) => s.Port = Text(v))
        .Add("enabled", Kind.Bool, (s, v) => s.Enabled = v.GetValue<bool>())
        .Add("autostart", Kind.Bool, (s, v) => s.Autostart = v.GetValue<bool>())
        .Add("initial", Kind.Dict, (s, v) => s.Initial = v.AsObject());

    /// <summary>
    /// Most dongles one application drives.
    /// </summary>
    public const int MaxDongles = 8;

    private static readonly System.Text.RegularExpressions.Regex DongleIdPattern = new("^[a-z0-9][a-z0-9_-]{0,15}$");

    // Entries of [[sniffer.dongle]]: each must be a table with known keys of the right type.
    private static List<DongleSettings> ParseDongles(JsonArray entries)
    {
        var result = new List<DongleSettings>();
        foreach (var entry in entries)
        {
            if (entry is not JsonObject table)
            {
                throw new ConfigFileException("[sniffer] dongle: every entry must be a table ([[sniffer.dongle]])");
            }

            result.Add(Apply(DongleSection, table, []));
        }

        return result;
    }

    private static readonly Section<McpSettings> McpSection = new Section<McpSettings>("mcp")
        .Add("enabled", Kind.Bool, (s, v) => s.Enabled = v.GetValue<bool>())
        .Add("host", Kind.Str, (s, v) => s.Host = Text(v))
        .Add("port", Kind.Int, (s, v) => s.Port = (int)Json.AsLong(v))
        .Add("token_file", Kind.Str, (s, v) => s.TokenFile = Text(v))
        .Add("max_wait_s", Kind.Float, (s, v) => s.MaxWaitS = Json.AsDouble(v))
        .Add("max_response_chars", Kind.Int, (s, v) => s.MaxResponseChars = (int)Json.AsLong(v));

    private static readonly Section<MqttSettings> MqttSection = new Section<MqttSettings>("mqtt")
        .Add("enabled", Kind.Bool, (s, v) => s.Enabled = v.GetValue<bool>())
        .Add("host", Kind.Str, (s, v) => s.Host = Text(v))
        .Add("port", Kind.Int, (s, v) => s.Port = (int)Json.AsLong(v))
        .Add("username", Kind.Str, (s, v) => s.Username = Text(v))
        .Add("tls", Kind.Bool, (s, v) => s.Tls = v.GetValue<bool>())
        .Add("cafile", Kind.Str, (s, v) => s.Cafile = Text(v))
        .Add("insecure", Kind.Bool, (s, v) => s.Insecure = v.GetValue<bool>())
        .Add("client_id", Kind.Str, (s, v) => s.ClientId = Text(v))
        .Add("id", Kind.Str, (s, v) => s.Id = Text(v))
        .Add("prefix", Kind.Str, (s, v) => s.Prefix = Text(v))
        .Add("keepalive", Kind.Int, (s, v) => s.Keepalive = (int)Json.AsLong(v))
        .Add("status_interval_s", Kind.Int, (s, v) => s.StatusIntervalS = (int)Json.AsLong(v))
        .Add("filter", Kind.Dict, (s, v) => s.Filter = v.AsObject())
        .Add("max_per_topic_per_s", Kind.Int, (s, v) => s.MaxPerTopicPerS = (int)Json.AsLong(v))
        .Add("max_total_per_s", Kind.Int, (s, v) => s.MaxTotalPerS = (int)Json.AsLong(v))
        .Add("adv_dedupe_ms", Kind.Int, (s, v) => s.AdvDedupeMs = (int)Json.AsLong(v))
        .Add("queue_size", Kind.Int, (s, v) => s.QueueSize = (int)Json.AsLong(v))
        .Add("ha_discovery", Kind.Bool, (s, v) => s.HaDiscovery = v.GetValue<bool>())
        .Add("ha_control", Kind.Bool, (s, v) => s.HaControl = v.GetValue<bool>())
        .Add("ha_discovery_prefix", Kind.Str, (s, v) => s.HaDiscoveryPrefix = Text(v))
        .Add("ha_state_interval_s", Kind.Int, (s, v) => s.HaStateIntervalS = (int)Json.AsLong(v))
        .Add("ha_device_name", Kind.Str, (s, v) => s.HaDeviceName = Text(v));

    private static readonly Section<LogSettings> LogSection = new Section<LogSettings>("log")
        .Add("level", Kind.Str, (s, v) => s.Level = Text(v))
        .Add("file", Kind.Str, (s, v) => s.File = Text(v));

    private static readonly Section<WebSettings> WebSection = new Section<WebSettings>("web")
        .Add("enabled", Kind.Bool, (s, v) => s.Enabled = v.GetValue<bool>())
        .Add("require_login", Kind.Bool, (s, v) => s.RequireLogin = v.GetValue<bool>())
        .Add("block_embedding", Kind.Bool, (s, v) => s.BlockEmbedding = v.GetValue<bool>());

    private static readonly Section<DissectSettings> DissectSection = new Section<DissectSettings>("dissect")
        .Add("enabled", Kind.Bool, (s, v) => s.Enabled = v.GetValue<bool>())
        .Add("mqtt_decoded", Kind.Bool, (s, v) => s.MqttDecoded = v.GetValue<bool>());

    private static readonly Section<FirmwareSettings> FirmwareSection = new Section<FirmwareSettings>("firmware")
        .Add("prereleases", Kind.Bool, (s, v) => s.Prereleases = v.GetValue<bool>())
        .Add("check_on_start", Kind.Bool, (s, v) => s.CheckOnStart = v.GetValue<bool>());

    private static readonly Section<UiSettings> UiSection = new Section<UiSettings>("ui")
        .Add("language", Kind.Str, (s, v) => s.Language = Text(v).Trim().ToLowerInvariant());

    private static readonly string[] SectionNames = ["sniffer", "mcp", "mqtt", "log", "web", "dissect", "firmware", "ui"];

    /// <summary>
    /// First existing config file of the lookup chain, or null.
    /// </summary>
    public static string? DefaultConfigPath(IReadOnlyDictionary<string, string> env, string? workingDir = null) => FindConfig(env, workingDir).Path;

    /// <summary>
    /// First existing config file of the lookup chain with the reason why it is the one in use (or why there is none).
    /// </summary>
    public static (string? Path, string Reason) FindConfig(IReadOnlyDictionary<string, string> env, string? workingDir = null)
    {
        var candidates = new (string? Path, string Reason)[]
        {
            (env.GetValueOrDefault(EnvConfig), "environment variable " + EnvConfig),
            (Path.Combine(workingDir ?? ".", ConfigFileName), $"{ConfigFileName} in the working directory (it takes precedence over the file in the data directory)"),
            (StudioPaths.ConfigFile(env), "config.toml in the data directory"),
        };
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrEmpty(candidate.Path) && File.Exists(candidate.Path))
            {
                return candidate;
            }
        }

        return (null, "no config file found: defaults are in use");
    }

    // Converts a parsed TOML value into a JSON node (tables keep their order).
    private static JsonNode? ToJson(object? value) => value switch
    {
        null => null,
        TomlTable table => new JsonObject(table.Select(p => KeyValuePair.Create(p.Key, ToJson(p.Value)))),
        TomlArray array => new JsonArray(array.Select(ToJson).ToArray()),
        TomlTableArray tables => new JsonArray(tables.Select(ToJson).ToArray()), // [[array.of.tables]]
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        long l => JsonValue.Create(l),
        double d => JsonValue.Create(d),
        _ => JsonValue.Create(value.ToString()),
    };

    // Type check of a file value against the expected kind (bool is not an int; int is accepted for float).
    private static void CheckType(string section, string key, JsonNode value, Kind kind)
    {
        var ok = kind switch
        {
            Kind.Str => value is JsonValue v && v.TryGetValue<string>(out _),
            Kind.Bool => value is JsonValue b && b.TryGetValue<bool>(out _),
            Kind.Int => FrameFilter.IsInteger(value),
            Kind.Float => value is JsonValue n && n.GetValueKind() == System.Text.Json.JsonValueKind.Number,
            Kind.List => value is JsonArray,
            _ => value is JsonObject,
        };
        if (!ok)
        {
            throw new ConfigFileException($"[{section}] {key}: expected {KindName(kind)}");
        }
    }

    // Builds a section object from a TOML table (unknown / secret keys are errors).
    private static T Apply<T>(Section<T> section, JsonObject table, Dictionary<string, string> secretEnv) where T : new()
    {
        var obj = new T();
        foreach (var (key, value) in table)
        {
            if (secretEnv.TryGetValue(key, out var env))
            {
                throw new ConfigFileException($"[{section.Name}] {key}: secrets must not be stored in the config file; use the environment variable {env}"
                    + (section.Name == "mcp" ? " or token_file" : ""));
            }

            if (!section.Keys.TryGetValue(key, out var entry))
            {
                throw new ConfigFileException(
                    $"[{section.Name}] unknown key '{key}'; valid keys: {string.Join(", ", section.Keys.Keys.OrderBy(k => k, StringComparer.Ordinal))}");
            }

            CheckType(section.Name, key, value!, entry.Kind);
            entry.Set(obj, value!);
        }

        return obj;
    }

    // Lower-case, only [a-z0-9_-] (valid inside MQTT topics and client ids).
    internal static string SanitizeId(string text)
    {
        var chars = text.ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' ? c : '-').ToArray();
        return chars.Length == 0 ? "sniffer" : new string(chars);
    }

    // Range and consistency checks.
    private static void Validate(Settings settings)
    {
        var (sniffer, mcp, mqtt, log) = (settings.Sniffer, settings.Mcp, settings.Mqtt, settings.Log);
        if (sniffer.BufferFrames is < 100 or > 1_000_000)
        {
            throw new ConfigFileException("[sniffer] buffer_frames must be 100..1000000");
        }

        if (mcp.Port is not 0 and (< 1 or > 65535))
        {
            throw new ConfigFileException("[mcp] port must be 1..65535");
        }

        if (mqtt.Port is < 0 or > 65535)
        {
            throw new ConfigFileException("[mqtt] port must be 0..65535");
        }

        if (mqtt is { Tls: true, Insecure: false } && !string.IsNullOrEmpty(mqtt.Cafile))
        {
            // relative to the config file like token_file; a missing file is reported at startup, not at the first connect
            mqtt.Cafile = SettingsPaths.Resolve(mqtt.Cafile, settings.ConfigDir);
            if (!File.Exists(mqtt.Cafile))
            {
                throw new ConfigFileException($"[mqtt] cafile {mqtt.Cafile} does not exist");
            }
        }

        if (!LogLevels.Contains(log.Level.ToUpperInvariant()))
        {
            throw new ConfigFileException($"[log] level must be one of {string.Join(", ", LogLevels)}");
        }

        if (!UiLanguage.IsValid(settings.Ui.Language))
        {
            throw new ConfigFileException($"[ui] language must be one of {string.Join(", ", UiLanguage.Values)}");
        }

        foreach (var (name, value) in new[]
                 {
                     ("max_per_topic_per_s", mqtt.MaxPerTopicPerS), ("max_total_per_s", mqtt.MaxTotalPerS),
                     ("queue_size", mqtt.QueueSize), ("keepalive", mqtt.Keepalive),
                 })
        {
            if (value < 1)
            {
                throw new ConfigFileException($"[mqtt] {name} must be >= 1");
            }
        }

        try
        {
            new SnifferConfig().Merge(sniffer.Initial);
            FrameFilter.Compile(mqtt.Filter);
        }
        catch (Exception ex) when (ex is ConfigException or FilterException)
        {
            throw new ConfigFileException(ex.Message);
        }

        ValidateHomeAssistant(mqtt);
        ValidateDongles(sniffer);
        mqtt.Port = mqtt.Port != 0 ? mqtt.Port : mqtt.Tls ? 8883 : 1883;
        mqtt.Id = SanitizeId(mqtt.Id.Length > 0 ? mqtt.Id : Environment.MachineName);
        mqtt.ClientId = mqtt.ClientId.Length > 0 ? mqtt.ClientId : $"ble-sniffer-{mqtt.Id}";
        mqtt.Prefix = mqtt.Prefix.Trim('/');
    }

    // The Home Assistant keys of [mqtt] (the same texts appear in the file loader and on the Settings page).
    private static void ValidateHomeAssistant(MqttSettings mqtt)
    {
        mqtt.HaDiscoveryPrefix = mqtt.HaDiscoveryPrefix.Trim();
        if (!IsValidDiscoveryPrefix(mqtt.HaDiscoveryPrefix))
        {
            throw new ConfigFileException("[mqtt] ha_discovery_prefix must be 1-64 characters of A-Z a-z 0-9 _ - and / (no leading or trailing /, no empty part)");
        }

        if (mqtt.HaStateIntervalS is < 5 or > 3600)
        {
            throw new ConfigFileException("[mqtt] ha_state_interval_s must be 5..3600");
        }

        mqtt.HaDeviceName = mqtt.HaDeviceName.Trim();
        if (mqtt.HaDeviceName.Length > 64 || mqtt.HaDeviceName.Any(char.IsControl))
        {
            throw new ConfigFileException("[mqtt] ha_device_name must be at most 64 characters without control characters");
        }
    }

    /// <summary>
    /// True when the text is a usable Home Assistant discovery prefix (also used to check what is read back from the state file).
    /// </summary>
    public static bool IsValidDiscoveryPrefix(string prefix) => HaDiscoveryPrefixPattern.IsMatch(prefix);

    // Discovery prefix: slash separated parts of [A-Za-z0-9_-]; no wildcard, no empty part, at most 64 characters in all.
    private static readonly System.Text.RegularExpressions.Regex HaDiscoveryPrefixPattern =
        new("^(?=.{1,64}$)[A-Za-z0-9_-]+(/[A-Za-z0-9_-]+)*$");

    // The rules of [[sniffer.dongle]] (the same texts appear in the file loader, the Settings page and --port handling).
    private static void ValidateDongles(SnifferSettings sniffer)
    {
        if (sniffer.DedupeWindowMs is < 0 or > 50)
        {
            throw new ConfigFileException("[sniffer] dedupe_window_ms must be 0..50");
        }

        var entries = sniffer.Dongles;
        if (entries.Count == 0)
        {
            return;
        }

        if (entries.Count > MaxDongles)
        {
            throw new ConfigFileException($"[[sniffer.dongle]] at most {MaxDongles} dongles are supported");
        }

        if (entries.Count >= 2 && !string.IsNullOrEmpty(sniffer.Port))
        {
            throw new ConfigFileException("[sniffer] port (or --port) cannot be combined with several [[sniffer.dongle]] entries: use 'port' or 'serial' inside the entries");
        }

        foreach (var entry in entries)
        {
            if (!DongleIdPattern.IsMatch(entry.Id))
            {
                throw new ConfigFileException($"[[sniffer.dongle]] id '{entry.Id}' is not valid: use 1 to 16 characters of a-z, 0-9, '_' and '-', starting with a letter or digit");
            }

            if (entry.Port is not null && entry.Serial is not null)
            {
                throw new ConfigFileException($"[[sniffer.dongle]] '{entry.Id}': set either 'port' or 'serial', not both");
            }

            try
            {
                new SnifferConfig().Merge(sniffer.Initial).Merge(entry.Initial);
            }
            catch (ConfigException ex)
            {
                throw new ConfigFileException($"[[sniffer.dongle]] '{entry.Id}' initial: {ex.Message}");
            }
        }

        RequireUnique(entries.Select(e => e.Id), "id");
        RequireUnique(entries.Where(e => e.Serial is not null).Select(e => e.Serial!), "serial");
        RequireUnique(entries.Where(e => e.Port is not null).Select(e => e.Port!), "port");
        if (entries.Count(e => e.Port is null && e.Serial is null) > 1)
        {
            throw new ConfigFileException("[[sniffer.dongle]] at most one entry may have neither 'port' nor 'serial' (it finds its dongle automatically)");
        }

        if (!entries.Any(e => e.Enabled))
        {
            throw new ConfigFileException("[[sniffer.dongle]] at least one dongle must be enabled");
        }
    }

    // Two entries must not share a value of the same key.
    private static void RequireUnique(IEnumerable<string> values, string key)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (!seen.Add(value))
            {
                throw new ConfigFileException($"[[sniffer.dongle]] {key} '{value}' is used twice");
            }
        }
    }

    // Token: environment, else token_file, else the stored token (created on first use); enforces the "no token" rule.
    private static void ResolveToken(Settings settings, IReadOnlyDictionary<string, string> env, TokenStore? store)
    {
        var token = env.GetValueOrDefault(EnvMcpToken);
        var source = string.IsNullOrEmpty(token) ? TokenSource.None : TokenSource.Environment;
        var origin = source == TokenSource.Environment ? "environment variable " + EnvMcpToken : "";
        if (string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(settings.Mcp.TokenFile))
        {
            var path = SettingsPaths.Resolve(settings.Mcp.TokenFile, settings.ConfigDir);
            try
            {
                token = File.ReadAllText(path).Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ConfigFileException($"[mcp] token_file {path}: {ex.Message}");
            }

            (source, origin) = (TokenSource.File, "[mcp] token_file " + Path.GetFullPath(path));
        }

        var loopback = LoopbackHosts.Contains(settings.Mcp.Host);
        if (string.IsNullOrEmpty(token) && settings.Mcp.Enabled && !settings.NoAuth && store is not null)
        {
            token = store.GetOrCreate(); // last resort: neither the environment nor token_file gave a token
            (source, origin) = (TokenSource.Stored, "stored token " + store.Path);
        }

        settings.McpToken = string.IsNullOrEmpty(token) ? null : token;
        (settings.TokenSource, settings.TokenOrigin) = settings.McpToken is null ? (TokenSource.None, "") : (source, origin);
        if (settings.Mcp.Enabled && settings.McpToken is null && !(settings.NoAuth && loopback))
        {
            throw new ConfigFileException($"no MCP token: set the environment variable {EnvMcpToken} or [mcp] token_file " +
                                          "(--no-auth is only allowed together with a loopback host)");
        }

        if (settings.NoAuth && !loopback)
        {
            throw new ConfigFileException("--no-auth is only allowed with a loopback MCP host");
        }
    }

    /// <summary>
    /// Reads the TOML file into a JSON object, or an empty object when no file is used.
    /// </summary>
    public static JsonObject ReadFile(string? path)
    {
        if (path is null)
        {
            return [];
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConfigFileException($"cannot read {path}: {ex.Message}");
        }

        return ParseText(text, path);
    }

    /// <summary>
    /// Parses TOML text into a JSON object.
    /// </summary>
    /// <param name="text">The TOML text.</param>
    /// <param name="origin">Name used in the error message (the file path).</param>
    /// <exception cref="ConfigFileException">The text is not valid TOML.</exception>
    public static JsonObject ParseText(string text, string origin)
    {
        try
        {
            return (JsonObject)ToJson(TomlSerializer.Deserialize<TomlTable>(text))!;
        }
        catch (TomlException ex)
        {
            throw new ConfigFileException($"{origin}: {ex.Message}");
        }
    }

    /// <summary>
    /// Settings of the file content alone (plus defaults): no environment, no command line, no token. The Settings page
    /// uses it to validate an edit before the file is written and to show what the file says.
    /// </summary>
    /// <param name="data">Parsed file content (empty = no file).</param>
    /// <param name="path">The file the content comes from, null when there is none.</param>
    /// <param name="dataDir">The data directory (base of relative paths when there is no file).</param>
    /// <param name="validate">Run the range and consistency checks (the loader validates after the overrides instead).</param>
    /// <exception cref="ConfigFileException">Unknown key, wrong type or invalid value.</exception>
    public static Settings Build(JsonObject data, string? path, string dataDir, bool validate = true)
    {
        var unknown = data.Select(p => p.Key).Where(k => !SectionNames.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new ConfigFileException($"unknown section(s) [{string.Join(", ", unknown.Select(u => "'" + u + "'"))}]; valid: {string.Join(", ", SectionNames)}");
        }

        JsonObject Table(string name) => data[name] is JsonObject o ? (JsonObject)o.DeepClone() : [];
        var mqttTable = Table("mqtt");
        if (mqttTable.Remove("limits", out var limits))
        {
            if (limits is not JsonObject limitTable)
            {
                throw new ConfigFileException("[mqtt.limits] must be a table");
            }

            foreach (var (key, value) in limitTable.ToList())
            {
                mqttTable[key] = value?.DeepClone();
            }
        }

        var settings = new Settings
        {
            Sniffer = Apply(SnifferSection, Table("sniffer"), []),
            Mcp = Apply(McpSection, Table("mcp"), new() { ["token"] = EnvMcpToken }),
            Mqtt = Apply(MqttSection, mqttTable, new() { ["password"] = EnvMqttPassword }),
            Log = Apply(LogSection, Table("log"), []),
            Web = Apply(WebSection, Table("web"), []),
            Dissect = Apply(DissectSection, Table("dissect"), []),
            Firmware = Apply(FirmwareSection, Table("firmware"), []),
            Ui = Apply(UiSection, Table("ui"), []),
            DataDir = dataDir,
            ConfigFile = path is null ? null : Path.GetFullPath(path),
        };
        // paths of the file are relative to the file; without a file they are relative to the data directory, never to
        // the working directory (which depends on how the program was started)
        settings.ConfigDir = path is null ? settings.DataDir! : Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (settings.Sniffer.RecordDir.Length > 0)
        {
            settings.Sniffer.RecordDir = SettingsPaths.Resolve(settings.Sniffer.RecordDir, settings.ConfigDir);
        }

        if (settings.Log.File.Length > 0)
        {
            settings.Log.File = SettingsPaths.Resolve(settings.Log.File, settings.ConfigDir);
        }

        if (validate)
        {
            Validate(settings);
        }

        return settings;
    }

    /// <summary>
    /// The config keys the loader knows, per section (the Settings page must offer every one of them or name an exception).
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> KnownKeys { get; } = new Dictionary<string, IReadOnlyCollection<string>>
    {
        ["sniffer"] = SnifferSection.Keys.Keys, ["mcp"] = McpSection.Keys.Keys, ["mqtt"] = MqttSection.Keys.Keys,
        ["log"] = LogSection.Keys.Keys, ["web"] = WebSection.Keys.Keys, ["dissect"] = DissectSection.Keys.Keys,
        ["firmware"] = FirmwareSection.Keys.Keys, ["ui"] = UiSection.Keys.Keys,
    };

    /// <summary>
    /// Loads, merges and validates the configuration.
    /// </summary>
    /// <param name="configPath">Explicit file, or null to use the lookup chain (which may find none).</param>
    /// <param name="env">Environment variables (injected for tests).</param>
    /// <param name="overrides">Command line overrides, applied after the environment.</param>
    /// <param name="noAuth">The <c>--no-auth</c> flag.</param>
    /// <param name="workingDir">Directory searched for the default file name (default: the current directory).</param>
    /// <param name="tokenStore">Provides (and creates on first use) the stored token when neither the environment nor
    /// <c>token_file</c> has one; null = no stored token, such a start is an error.</param>
    public static Settings Load(string? configPath, IReadOnlyDictionary<string, string> env, Action<Settings>? overrides = null, bool noAuth = false,
        string? workingDir = null, TokenStore? tokenStore = null)
    {
        var (path, reason) = configPath is not null ? (configPath, "--config on the command line") : FindConfig(env, workingDir);
        var settings = Build(ReadFile(path), path, StudioPaths.DataDir(env), validate: false);
        settings.ConfigFileReason = reason;
        settings.NoAuth = noAuth;
        if (!string.IsNullOrEmpty(env.GetValueOrDefault(EnvMqttUser)))
        {
            settings.Mqtt.Username = env[EnvMqttUser];
        }

        settings.Mqtt.Password = env.GetValueOrDefault(EnvMqttPassword) is { Length: > 0 } pw ? pw : null;
        settings.MqttPasswordFromEnvironment = settings.Mqtt.Password is not null;
        overrides?.Invoke(settings);
        // a command line value is relative to the working directory: make every path absolute so it can be shown and reused
        settings.Sniffer.RecordDir = Path.GetFullPath(settings.Sniffer.RecordDir);
        settings.Log.File = settings.Log.File.Length > 0 ? Path.GetFullPath(settings.Log.File) : "";
        Validate(settings);
        ResolveToken(settings, env, tokenStore);
        return settings;
    }
}
