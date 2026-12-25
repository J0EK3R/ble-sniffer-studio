// Application settings: the typed form of the TOML configuration file (same sections as the Python bridge plus [web]).

using System.Text.Json.Nodes;
using BleSnifferStudio.Link;

namespace BleSnifferStudio.Config;

/// <summary>
/// One <c>[[sniffer.dongle]]</c> entry: a dongle the application opens. Two or more entries switch the application into
/// multi dongle mode; without entries one implicit dongle (<c>d1</c>) is built from the <c>[sniffer]</c> keys.
/// </summary>
public sealed class DongleSettings
{
    /// <summary>
    /// Short identifier (<c>^[a-z0-9][a-z0-9_-]{0,15}$</c>) used in MCP, MQTT, the UI and recordings.
    /// </summary>
    public string Id { get; set; } = "";

    /// <summary>
    /// Free text shown in the UI.
    /// </summary>
    public string Label { get; set; } = "";

    /// <summary>
    /// USB serial number of the dongle (see <c>--list-ports</c>); identifies it even when the port name changes. Excludes <see cref="Port"/>.
    /// </summary>
    public string? Serial { get; set; }

    /// <summary>
    /// Port name; excludes <see cref="Serial"/>. An entry with neither finds its dongle automatically (at most one entry may).
    /// </summary>
    public string? Port { get; set; }

    /// <summary>
    /// False: configured but not opened.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Start capturing when connected; null = the value of <c>[sniffer] autostart</c>.
    /// </summary>
    public bool? Autostart { get; set; }

    /// <summary>
    /// <c>[sniffer.dongle.initial]</c>: keys of the configure tool, merged over <c>[sniffer.initial]</c>.
    /// </summary>
    public JsonObject Initial { get; set; } = [];
}

/// <summary>
/// <c>[sniffer]</c> section.
/// </summary>
public sealed class SnifferSettings
{
    /// <summary>
    /// Serial port of the dongle; null = auto-detect.
    /// </summary>
    public string? Port { get; set; }

    /// <summary>
    /// VID:PID list used by the auto-detection.
    /// </summary>
    public List<string> UsbIds { get; set; } = [.. PortSelection.DefaultUsbIds];

    /// <summary>
    /// Start capturing as soon as the dongle is connected.
    /// </summary>
    public bool Autostart { get; set; } = true;

    /// <summary>
    /// Ring buffer size in frames.
    /// </summary>
    public int BufferFrames { get; set; } = 20000;

    /// <summary>
    /// Directory for recordings.
    /// </summary>
    public string RecordDir { get; set; } = "recordings";

    /// <summary>
    /// <c>[sniffer.initial]</c>: keys of the configure tool applied at startup.
    /// </summary>
    public JsonObject Initial { get; set; } = [];

    /// <summary>
    /// <c>[[sniffer.dongle]]</c> entries (empty = the classic single dongle described by the keys above).
    /// </summary>
    public List<DongleSettings> Dongles { get; set; } = [];

    /// <summary>
    /// Window in ms in which the same frame heard by two different dongles counts once (0 = off).
    /// </summary>
    public int DedupeWindowMs { get; set; } = 5;

    /// <summary>
    /// True when two or more dongles are configured (the multi dongle surface of MCP, MQTT and the UI).
    /// </summary>
    public bool IsMulti() => Dongles.Count >= 2;
}

/// <summary>
/// <c>[mcp]</c> section (also the listener of the web UI).
/// </summary>
public sealed class McpSettings
{
    /// <summary>
    /// Serve MCP.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Bind address.
    /// </summary>
    public string Host { get; set; } = "127.0.0.1";

    /// <summary>
    /// Port; 0 lets the OS choose.
    /// </summary>
    public int Port { get; set; } = SettingsLoader.DefaultMcpPort;

    /// <summary>
    /// File holding the bearer token.
    /// </summary>
    public string? TokenFile { get; set; }

    /// <summary>
    /// Upper limit of wait_for in seconds.
    /// </summary>
    public double MaxWaitS { get; set; } = 120;

    /// <summary>
    /// Hard cap of one tool answer in characters.
    /// </summary>
    public int MaxResponseChars { get; set; } = 30000;
}

/// <summary>
/// <c>[mqtt]</c> section; the keys of <c>[mqtt.limits]</c> are flattened into it.
/// </summary>
public sealed class MqttSettings
{
    /// <summary>
    /// Publish to MQTT.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Broker host.
    /// </summary>
    public string Host { get; set; } = "localhost";

    /// <summary>
    /// Broker port; 0 = 1883, or 8883 with TLS.
    /// </summary>
    public int Port { get; set; }

    /// <summary>
    /// User name.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// Password (environment only, never in the file).
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Use TLS.
    /// </summary>
    public bool Tls { get; set; }

    /// <summary>
    /// CA certificate file for TLS.
    /// </summary>
    public string Cafile { get; set; } = "";

    /// <summary>
    /// Skip the TLS certificate host name check.
    /// </summary>
    public bool Insecure { get; set; }

    /// <summary>
    /// MQTT client id; default <c>ble-sniffer-&lt;id&gt;</c>.
    /// </summary>
    public string ClientId { get; set; } = "";

    /// <summary>
    /// Topic id; default the machine name.
    /// </summary>
    public string Id { get; set; } = "";

    /// <summary>
    /// Topic prefix.
    /// </summary>
    public string Prefix { get; set; } = "ble-sniffer";

    /// <summary>
    /// Keep-alive in seconds.
    /// </summary>
    public int Keepalive { get; set; } = 30;

    /// <summary>
    /// Interval of the periodic status publication.
    /// </summary>
    public int StatusIntervalS { get; set; } = 30;

    /// <summary>
    /// Frame filter for the published frames.
    /// </summary>
    public JsonObject Filter { get; set; } = [];

    /// <summary>
    /// Rate limit per topic.
    /// </summary>
    public int MaxPerTopicPerS { get; set; } = 10;

    /// <summary>
    /// Rate limit over all frame topics.
    /// </summary>
    public int MaxTotalPerS { get; set; } = 100;

    /// <summary>
    /// De-duplication window of identical advertising frames in ms (0 = off).
    /// </summary>
    public int AdvDedupeMs { get; set; } = 1000;

    /// <summary>
    /// Size of the publish queue.
    /// </summary>
    public int QueueSize { get; set; } = 2000;

    /// <summary>
    /// Publish Home Assistant MQTT discovery and a low-rate state (needs <see cref="Enabled"/>).
    /// </summary>
    public bool HaDiscovery { get; set; } = true;

    /// <summary>
    /// Let Home Assistant operate the sniffer (capture on/off, recording): subscribes to the command topics. Off by default,
    /// because everybody who can write to the broker could operate the dongle.
    /// </summary>
    public bool HaControl { get; set; }

    /// <summary>
    /// Discovery prefix of Home Assistant (its MQTT integration setting, default <c>homeassistant</c>).
    /// </summary>
    public string HaDiscoveryPrefix { get; set; } = "homeassistant";

    /// <summary>
    /// Seconds between two Home Assistant state messages that only differ in continuous values (frames per second, CRC errors).
    /// </summary>
    public int HaStateIntervalS { get; set; } = 10;

    /// <summary>
    /// Name of the device in Home Assistant; empty = <c>BLE Sniffer &lt;id&gt;</c>.
    /// </summary>
    public string HaDeviceName { get; set; } = "";
}

/// <summary>
/// <c>[log]</c> section.
/// </summary>
public sealed class LogSettings
{
    /// <summary>
    /// DEBUG, INFO, WARNING or ERROR.
    /// </summary>
    public string Level { get; set; } = "INFO";

    /// <summary>
    /// Log file (rotating, 5 x 1 MB); empty = console only.
    /// </summary>
    public string File { get; set; } = "";
}

/// <summary>
/// <c>[web]</c> section (new in Studio).
/// </summary>
public sealed class WebSettings
{
    /// <summary>
    /// Serve the web UI on the listener of <c>[mcp]</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Ask for the access token (login page, session cookie) before the web UI is served. Default off: the web UI is
    /// open, only <c>/mcp</c> keeps its bearer token. A missing key means off, also for config files of older versions.
    /// </summary>
    public bool RequireLogin { get; set; }

    /// <summary>
    /// Forbid other sites to show the web UI in an iframe (<c>X-Frame-Options: SAMEORIGIN</c> and CSP
    /// <c>frame-ancestors 'self'</c> on every response). Default off: the UI can be embedded; a missing key means off.
    /// </summary>
    public bool BlockEmbedding { get; set; }
}

/// <summary>
/// <c>[dissect]</c> section (new in Studio): the protocol dissection layer.
/// </summary>
public sealed class DissectSettings
{
    /// <summary>
    /// Track connections, reassemble L2CAP, learn the GATT map and serve the dissection tools. Off restores the plain
    /// 16 tool behaviour of the Python bridge.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Also publish dissected summaries of published frames under <c>&lt;base&gt;/decoded/...</c> (needs MQTT and Enabled).
    /// The existing frame topics and payloads are unchanged.
    /// </summary>
    public bool MqttDecoded { get; set; }
}

/// <summary>
/// <c>[firmware]</c> section (new in Studio): the dongle firmware update. Nothing here makes the studio use the network by
/// itself except <see cref="CheckOnStart"/>, and that only checks.
/// </summary>
public sealed class FirmwareSettings
{
    /// <summary>
    /// Offer pre-releases of the dongle firmware as well.
    /// </summary>
    public bool Prereleases { get; set; }

    /// <summary>
    /// Ask GitHub once at start whether a newer firmware exists (never flashes).
    /// </summary>
    public bool CheckOnStart { get; set; }
}

/// <summary>
/// <c>[ui]</c> section (new in Studio): the language of the user interface.
/// </summary>
public sealed class UiSettings
{
    /// <summary>
    /// <c>system</c> (follow the browser or the operating system, English when neither is German), <c>en</c> or <c>de</c>.
    /// </summary>
    public string Language { get; set; } = UiLanguage.System;
}

/// <summary>
/// Where the effective access token comes from.
/// </summary>
public enum TokenSource
{
    /// <summary>No token (authentication off, or MCP off).</summary>
    None,

    /// <summary>The environment variable <c>BLE_SNIFFER_MCP_TOKEN</c>.</summary>
    Environment,

    /// <summary>The file named by <c>[mcp] token_file</c>.</summary>
    File,

    /// <summary>The token the application stores itself (can be regenerated in the UI).</summary>
    Stored,
}

/// <summary>
/// Everything the application needs.
/// </summary>
public sealed class Settings
{
    /// <summary>
    /// <c>[sniffer]</c>.
    /// </summary>
    public SnifferSettings Sniffer { get; set; } = new();

    /// <summary>
    /// <c>[mcp]</c>.
    /// </summary>
    public McpSettings Mcp { get; set; } = new();

    /// <summary>
    /// <c>[mqtt]</c>.
    /// </summary>
    public MqttSettings Mqtt { get; set; } = new();

    /// <summary>
    /// <c>[log]</c>.
    /// </summary>
    public LogSettings Log { get; set; } = new();

    /// <summary>
    /// <c>[web]</c>.
    /// </summary>
    public WebSettings Web { get; set; } = new();

    /// <summary>
    /// <c>[dissect]</c>.
    /// </summary>
    public DissectSettings Dissect { get; set; } = new();

    /// <summary>
    /// <c>[firmware]</c>.
    /// </summary>
    public FirmwareSettings Firmware { get; set; } = new();

    /// <summary>
    /// <c>[ui]</c>.
    /// </summary>
    public UiSettings Ui { get; set; } = new();

    /// <summary>
    /// The resolved MCP bearer token (null = authentication disabled or MCP off).
    /// </summary>
    public string? McpToken { get; set; }

    /// <summary>
    /// The MQTT password comes from <c>BLE_SNIFFER_MQTT_PASSWORD</c>: it wins over the stored one and cannot be changed in the UI.
    /// </summary>
    public bool MqttPasswordFromEnvironment { get; set; }

    /// <summary>
    /// Where <see cref="McpToken"/> comes from.
    /// </summary>
    public TokenSource TokenSource { get; set; }

    /// <summary>
    /// Human readable origin of the token: the variable name or the file path (never the token itself).
    /// </summary>
    public string TokenOrigin { get; set; } = "";

    /// <summary>
    /// The per-user data directory (null in tests that build settings by hand: nothing is persisted then).
    /// </summary>
    public string? DataDir { get; set; }

    /// <summary>
    /// The config file in use, null when the settings come from defaults and environment only.
    /// </summary>
    public string? ConfigFile { get; set; }

    /// <summary>
    /// Why <see cref="ConfigFile"/> is the file in use (the lookup rule), or why there is none.
    /// </summary>
    public string ConfigFileReason { get; set; } = "";

    /// <summary>
    /// <c>--no-auth</c>: serve MCP without a token (loopback only).
    /// </summary>
    public bool NoAuth { get; set; }

    /// <summary>
    /// <c>--require-login</c>: the web login is forced on for this run; the Settings page cannot switch it off.
    /// </summary>
    public bool RequireLoginForced { get; set; }

    /// <summary>
    /// Directory of the config file (base of relative paths).
    /// </summary>
    public string ConfigDir { get; set; } = ".";
}
