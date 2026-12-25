// What the Settings page offers: one entry per key of the config file (the file stays an equal alternative).
//
// The catalog is the single list the page, the save logic and the coverage test work from. A key of the settings model
// that is neither here nor in Exceptions fails the test SettingsCoverageTests, so a new key cannot be forgotten.

using System.Text.Json.Nodes;

namespace BleSnifferStudio.Config;

/// <summary>
/// The shape of a setting's value.
/// </summary>
public enum FieldKind
{
    /// <summary>Free text; empty = not set.</summary>
    Text,

    /// <summary>Whole number.</summary>
    Int,

    /// <summary>Decimal number.</summary>
    Float,

    /// <summary>Yes / no.</summary>
    Bool,

    /// <summary>One of <see cref="SettingField.Choices"/>.</summary>
    Choice,

    /// <summary>Comma separated list of texts.</summary>
    List,

    /// <summary>A JSON object (a filter).</summary>
    Json,
}

/// <summary>
/// When a saved change takes effect.
/// </summary>
public enum ApplyMode
{
    /// <summary>At once, without a restart.</summary>
    Immediate,

    /// <summary>After the program is started again.</summary>
    Restart,
}

/// <summary>
/// One setting of the config file as the page offers it.
/// </summary>
/// <param name="Section">TOML section.</param>
/// <param name="Key">TOML key.</param>
/// <param name="Label">Short caption.</param>
/// <param name="Help">One sentence of explanation.</param>
/// <param name="Kind">Value shape.</param>
/// <param name="Apply">When a change takes effect.</param>
/// <param name="Topic">Id of the leaf of the settings tree the setting belongs to (for example <c>mqtt/broker</c>); the tree itself lives in the UI.</param>
/// <param name="Get">Reads the current value from a settings object.</param>
/// <param name="Advanced">Shown in the collapsed "Advanced" area of its leaf.</param>
/// <param name="Choices">Values of a <see cref="FieldKind.Choice"/>.</param>
public sealed record SettingField(string Section, string Key, string Label, string Help, FieldKind Kind, ApplyMode Apply, string Topic,
    Func<Settings, JsonNode?> Get, bool Advanced = false, string[]? Choices = null)
{
    /// <summary>
    /// <c>section.key</c>, the name used in forms and messages.
    /// </summary>
    public string Id => $"{Section}.{Key}";
}

/// <summary>
/// All settings of the config file.
/// </summary>
public static class SettingsCatalog
{
    /// <summary>Leaf <c>dongles/connection</c>.</summary>
    public const string TopicConnection = "dongles/connection";

    /// <summary>Leaf <c>dongles/firmware</c> (the two firmware options; the update itself is a special block of the leaf).</summary>
    public const string TopicFirmware = "dongles/firmware";

    /// <summary>Leaf <c>capture/recording</c>.</summary>
    public const string TopicRecording = "capture/recording";

    /// <summary>Leaf <c>capture/buffer</c>.</summary>
    public const string TopicBuffer = "capture/buffer";

    /// <summary>Leaf <c>capture/dissection</c>.</summary>
    public const string TopicDissection = "capture/dissection";

    /// <summary>Leaf <c>access/token</c> (the token file; the token itself is a special block of the leaf).</summary>
    public const string TopicToken = "access/token";

    /// <summary>Leaf <c>access/mcp</c>.</summary>
    public const string TopicMcpServer = "access/mcp";

    /// <summary>Leaf <c>access/web</c> (web UI switch, bind address; LAN access is a special block of the leaf).</summary>
    public const string TopicWeb = "access/web";

    /// <summary>Leaf <c>mqtt/broker</c>.</summary>
    public const string TopicBroker = "mqtt/broker";

    /// <summary>Leaf <c>mqtt/topics</c> (topics and limits).</summary>
    public const string TopicMqttTopics = "mqtt/topics";

    /// <summary>Leaf <c>mqtt/home-assistant</c> (keys of the <c>[mqtt]</c> section with the prefix <c>ha_</c>).</summary>
    public const string TopicHomeAssistant = "mqtt/home-assistant";

    /// <summary>
    /// Leaf <c>general/appearance</c> (the language; the colour scheme is a special block of the leaf).
    /// </summary>
    public const string TopicAppearance = "general/appearance";

    /// <summary>Leaf <c>general/logging</c>.</summary>
    public const string TopicLogging = "general/logging";

    /// <summary>
    /// Keys of the settings model that are deliberately not plain fields: <c>sniffer.initial</c> has its own page
    /// ("Save as startup configuration" on Configure); the MQTT password is a secret and has its own control;
    /// <c>sniffer.dongle</c> (file key; <c>sniffer.dongles</c> is the model property) is a list of tables and has its own card on the Settings page;
    /// <c>web.require_login</c> is a switch of the token card (it needs a form post so the browser receives its session cookie).
    /// </summary>
    public static IReadOnlyCollection<string> Exceptions { get; } = ["sniffer.initial", "mqtt.password", "sniffer.dongle", "sniffer.dongles", "web.require_login"];

    /// <summary>
    /// The keys that live in the <c>[mqtt.limits]</c> table of the file.
    /// </summary>
    public static IReadOnlyCollection<string> MqttLimitKeys { get; } = ["filter", "max_per_topic_per_s", "max_total_per_s", "adv_dedupe_ms", "queue_size"];

    /// <summary>
    /// Every setting, in display order.
    /// </summary>
    public static IReadOnlyList<SettingField> Fields { get; } =
    [
        new("sniffer", "port", "Serial port", "Empty: find the dongle automatically.", FieldKind.Text, ApplyMode.Immediate, TopicConnection, s => s.Sniffer.Port),
        new("sniffer", "autostart", "Start capturing when connected", "Start the capture as soon as the dongle is connected.", FieldKind.Bool, ApplyMode.Restart, TopicConnection, s => s.Sniffer.Autostart),
        new("sniffer", "record_dir", "Recording directory", "Where pcapng / pcap files are written. Relative: to the config file.", FieldKind.Text, ApplyMode.Restart, TopicRecording, s => s.Sniffer.RecordDir),
        new("sniffer", "buffer_frames", "Buffer size (frames)", "Ring buffer of the newest frames (100 to 1000000).", FieldKind.Int, ApplyMode.Restart, TopicBuffer, s => s.Sniffer.BufferFrames, true),
        new("sniffer", "dedupe_window_ms", "Duplicate window (ms)", "Several dongles: the same frame heard by two dongles inside this time counts once; 0 = off.", FieldKind.Int, ApplyMode.Restart, TopicBuffer, s => s.Sniffer.DedupeWindowMs, true),
        new("sniffer", "usb_ids", "USB ids for auto-detection", "VID:PID list, comma separated; used when no product name matches.", FieldKind.List, ApplyMode.Immediate, TopicConnection, s => new JsonArray(s.Sniffer.UsbIds.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()), true),

        new("mcp", "enabled", "MCP server", "Serve MCP (and the web UI) on the listener.", FieldKind.Bool, ApplyMode.Restart, TopicMcpServer, s => s.Mcp.Enabled),
        new("mcp", "host", "Bind address", "127.0.0.1 = this PC only; 0.0.0.0 = reachable from the LAN (plain HTTP, needs a firewall rule).", FieldKind.Text, ApplyMode.Restart, TopicWeb, s => s.Mcp.Host),
        new("mcp", "port", "Port", "TCP port of MCP and the web UI.", FieldKind.Int, ApplyMode.Restart, TopicMcpServer, s => s.Mcp.Port),
        new("web", "enabled", "Web UI", "Serve this web UI on the same port.", FieldKind.Bool, ApplyMode.Restart, TopicWeb, s => s.Web.Enabled),
        new("web", "block_embedding", "Block embedding in other sites", "On: other sites cannot show this web UI in an iframe (X-Frame-Options and frame-ancestors). Off: it can be embedded, which also allows clickjacking by a hostile page. Applies at once.", FieldKind.Bool, ApplyMode.Immediate, TopicWeb, s => s.Web.BlockEmbedding),
        new("mcp", "token_file", "Token file", "Read the access token from this file instead of using the stored token.", FieldKind.Text, ApplyMode.Restart, TopicToken, s => s.Mcp.TokenFile, true),
        new("mcp", "max_wait_s", "Longest wait_for (s)", "Upper limit of the wait_for tool.", FieldKind.Float, ApplyMode.Restart, TopicMcpServer, s => s.Mcp.MaxWaitS, true),
        new("mcp", "max_response_chars", "Largest tool answer (characters)", "Hard cap of one MCP answer.", FieldKind.Int, ApplyMode.Restart, TopicMcpServer, s => s.Mcp.MaxResponseChars, true),

        new("mqtt", "enabled", "Publish to MQTT", "Publish frames and the status to a broker.", FieldKind.Bool, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Enabled),
        new("mqtt", "host", "Broker host", "Name or address of the MQTT broker.", FieldKind.Text, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Host),
        new("mqtt", "port", "Broker port", "0 = 1883, or 8883 with TLS.", FieldKind.Int, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Port),
        new("mqtt", "tls", "Use TLS", "Encrypt the connection to the broker.", FieldKind.Bool, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Tls),
        new("mqtt", "username", "User name", "Empty: connect without a user.", FieldKind.Text, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Username),
        new("mqtt", "id", "Topic id", "Identifies this PC in the topics; empty: the computer name.", FieldKind.Text, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.Id),
        new("mqtt", "prefix", "Topic prefix", "First part of every topic.", FieldKind.Text, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.Prefix),
        new("mqtt", "insecure", "Skip the certificate name check", "TLS only. Weakens the protection: use only for a broker with a self-signed certificate.", FieldKind.Bool, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Insecure, true),
        new("mqtt", "cafile", "CA certificate file", "TLS only: certificate authority of the broker.", FieldKind.Text, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Cafile, true),
        new("mqtt", "client_id", "Client id", "Empty: ble-sniffer-<topic id>.", FieldKind.Text, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.ClientId, true),
        new("mqtt", "keepalive", "Keep-alive (s)", "MQTT keep-alive interval.", FieldKind.Int, ApplyMode.Immediate, TopicBroker, s => s.Mqtt.Keepalive, true),
        new("mqtt", "status_interval_s", "Status interval (s)", "How often the status is published.", FieldKind.Int, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.StatusIntervalS, true),
        new("mqtt", "filter", "Frame filter", "Only matching frames are published; the same filter object as get_frames, for example {\"crc_ok\": true}.", FieldKind.Json, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.Filter, true),
        new("mqtt", "max_per_topic_per_s", "Frames per topic and second", "Rate limit per topic.", FieldKind.Int, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.MaxPerTopicPerS, true),
        new("mqtt", "max_total_per_s", "Frames per second in total", "Rate limit over all frame topics.", FieldKind.Int, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.MaxTotalPerS, true),
        new("mqtt", "adv_dedupe_ms", "Advertising de-duplication (ms)", "Identical advertising frames of one device inside this time are suppressed; 0 = off.", FieldKind.Int, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.AdvDedupeMs, true),
        new("mqtt", "queue_size", "Publish queue size", "Frames waiting for the broker.", FieldKind.Int, ApplyMode.Immediate, TopicMqttTopics, s => s.Mqtt.QueueSize, true),

        new("mqtt", "ha_discovery", "Show in Home Assistant", "Publish MQTT discovery and a slow state, so the sniffer appears in Home Assistant by itself (needs MQTT above). Off removes the device again.", FieldKind.Bool, ApplyMode.Immediate, TopicHomeAssistant, s => s.Mqtt.HaDiscovery),
        new("mqtt", "ha_control", "Allow control from Home Assistant", "Home Assistant may start and stop the capture and the recording. Off by default: everybody who can write to the broker could then operate the dongle; protect the broker with a user and access rules.", FieldKind.Bool, ApplyMode.Immediate, TopicHomeAssistant, s => s.Mqtt.HaControl),
        new("mqtt", "ha_discovery_prefix", "Discovery prefix", "Must match the discovery prefix of the Home Assistant MQTT integration (default homeassistant).", FieldKind.Text, ApplyMode.Immediate, TopicHomeAssistant, s => s.Mqtt.HaDiscoveryPrefix, true),
        new("mqtt", "ha_state_interval_s", "State interval (s)", "Frames per second and CRC errors are sent at most this often (5 to 3600); changes of the mode or of a switch are sent at once.", FieldKind.Int, ApplyMode.Immediate, TopicHomeAssistant, s => s.Mqtt.HaStateIntervalS, true),
        new("mqtt", "ha_device_name", "Device name", "Name of the device in Home Assistant; empty: BLE Sniffer <topic id>.", FieldKind.Text, ApplyMode.Immediate, TopicHomeAssistant, s => s.Mqtt.HaDeviceName, true),

        new("dissect", "enabled", "Protocol dissection", "Connection tracking, field trees and the dissection tools. Off = exactly the 16 original tools.", FieldKind.Bool, ApplyMode.Restart, TopicDissection, s => s.Dissect.Enabled),
        new("dissect", "mqtt_decoded", "Publish decoded summaries to MQTT", "Also publish <base>/decoded/... (needs MQTT and dissection).", FieldKind.Bool, ApplyMode.Immediate, TopicDissection, s => s.Dissect.MqttDecoded),

        new("firmware", "prereleases", "Offer pre-releases", "Also offer pre-releases of the dongle firmware (test versions). Off: only stable releases.", FieldKind.Bool, ApplyMode.Immediate, TopicFirmware, s => s.Firmware.Prereleases),
        new("firmware", "check_on_start", "Check for a new firmware at start", "Ask GitHub once when the program starts. Never flashes by itself. Off: the network is used only when you press Check for updates.", FieldKind.Bool, ApplyMode.Immediate, TopicFirmware, s => s.Firmware.CheckOnStart),

        new("log", "level", "Log level", "How much the program writes to the console, the activity feed and the file.", FieldKind.Choice, ApplyMode.Restart, TopicLogging, s => s.Log.Level.ToUpperInvariant(), false, ["DEBUG", "INFO", "WARNING", "ERROR"]),
        new("log", "file", "Log file", "Rotating log file (5 x 1 MB); empty: no file.", FieldKind.Text, ApplyMode.Restart, TopicLogging, s => s.Log.File, true),

        new("ui", "language", "Language", "Language of the user interface: System follows the browser or the operating system. Applies after the page reloads; no restart needed.", FieldKind.Choice, ApplyMode.Immediate, TopicAppearance, s => s.Ui.Language, false, [.. UiLanguage.Values]),
    ];
}
