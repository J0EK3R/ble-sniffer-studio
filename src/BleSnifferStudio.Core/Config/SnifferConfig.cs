// Dongle configuration: validation, partial updates and the firmware command sequences (port of sniffer_config.py).
//
// SnifferConfig holds the settings of BOTH modes (switching the mode keeps the other mode's values). Merge applies a
// partial update (the keys of the "configure" tool) and validates it with the same parsers the Wireshark extcap
// uses, before anything is sent to the dongle. BuildCommands mirrors configure() of the extcap and DecodeContext
// tells the decoder how to interpret the frames of that configuration.

using System.Text.Json;
using System.Text.Json.Nodes;
using BleSnifferStudio.Protocol;

namespace BleSnifferStudio.Config;

/// <summary>
/// An invalid configuration value or key; the message is shown to the caller verbatim.
/// </summary>
public sealed class ConfigException(string message) : Exception(message);

/// <summary>
/// All settings of the dongle (both modes). Immutable; use <see cref="Merge"/> to derive a new one.
/// </summary>
public sealed record SnifferConfig
{
    /// <summary>
    /// BLE capture mode.
    /// </summary>
    public const string ModeBle = "ble";

    /// <summary>
    /// XN297L capture mode.
    /// </summary>
    public const string ModeXn = "xn297l";

    /// <summary>
    /// Message when the firmware rejects <c>mode ble</c>.
    /// </summary>
    public const string FirmwareTooOld = "The dongle firmware does not support the BLE sniffer (command 'mode ble' " +
        "rejected). Flash firmware 2.1.0 or newer (firmware/prebuilt/).";

    /// <summary>
    /// Message when the firmware rejects <c>bfollow</c>.
    /// </summary>
    public const string FirmwareNoFollow = "The dongle firmware cannot follow a device (command 'bfollow' rejected). " +
        "Flash firmware 2.1.0 or newer (firmware/prebuilt/).";

    /// <summary>
    /// Keys valid in BLE mode.
    /// </summary>
    public static readonly string[] BleKeys = ["adv_channels", "dwell_ms", "rssi_min", "only_advertising", "follow_scan_rsp", "follow"];

    /// <summary>
    /// Keys valid in XN297L mode.
    /// </summary>
    public static readonly string[] XnKeys =
        ["sync_mode", "address", "address_length", "payload_length", "channels", "xn_dwell_ms", "rate", "scrambled", "extra_bytes", "sync", "raw_length"];

    /// <summary>
    /// Valid XN297L sync modes.
    /// </summary>
    public static readonly string[] SyncModes = ["address", "promiscuous", "raw"];

    /// <summary>
    /// Capture mode: "ble" or "xn297l".
    /// </summary>
    public string Mode { get; init; } = ModeBle;

    /// <summary>
    /// BLE: advertising channels in hop order.
    /// </summary>
    public string AdvChannels { get; init; } = "37,38,39";

    /// <summary>
    /// BLE: ms per advertising channel, 0 = stay on the first.
    /// </summary>
    public int DwellMs { get; init; } = 300;

    /// <summary>
    /// BLE: hide weaker advertising packets (-127 = off).
    /// </summary>
    public int RssiMin { get; init; } = Xn297l.RssiOff;

    /// <summary>
    /// BLE: never follow connections.
    /// </summary>
    public bool OnlyAdvertising { get; init; }

    /// <summary>
    /// BLE: report SCAN_REQ / SCAN_RSP of the followed device.
    /// </summary>
    public bool FollowScanRsp { get; init; } = true;

    /// <summary>
    /// BLE: "off" or "AABBCCDDEEFF[,type]".
    /// </summary>
    public string Follow { get; init; } = "off";

    /// <summary>
    /// XN297L: address, promiscuous or raw.
    /// </summary>
    public string SyncMode { get; init; } = "promiscuous";

    /// <summary>
    /// XN297L address mode: TX_ADDR order hex.
    /// </summary>
    public string? Address { get; init; }

    /// <summary>
    /// XN297L promiscuous: address length.
    /// </summary>
    public int AddressLength { get; init; } = 5;

    /// <summary>
    /// XN297L: payload length, 0 = find via CRC.
    /// </summary>
    public int PayloadLength { get; init; }

    /// <summary>
    /// XN297L: RF channels (MHz - 2400).
    /// </summary>
    public string Channels { get; init; } = "2,26,80";

    /// <summary>
    /// XN297L: ms per channel.
    /// </summary>
    public int XnDwellMs { get; init; } = 300;

    /// <summary>
    /// XN297L data rate name.
    /// </summary>
    public string Rate { get; init; } = "nrf1m";

    /// <summary>
    /// XN297L: scrambler on.
    /// </summary>
    public bool Scrambled { get; init; } = true;

    /// <summary>
    /// XN297L: extra bytes captured after the frame.
    /// </summary>
    public int ExtraBytes { get; init; }

    /// <summary>
    /// XN297L raw mode: sync word hex.
    /// </summary>
    public string Sync { get; init; } = "AAAAAA";

    /// <summary>
    /// XN297L raw mode: bytes captured after the sync word.
    /// </summary>
    public int RawLength { get; init; } = 64;

    // Python repr of a sorted list of strings, used in error messages ("['a', 'b']").
    private static string PyList(IEnumerable<string> items) => "[" + string.Join(", ", items.Select(i => "'" + i + "'")) + "]";

    private static string PyStr(JsonNode? node) => Storage.FrameFilter.PyStr(node);

    private static int Int(JsonNode? value, string key, int low, int high)
    {
        if (!Storage.FrameFilter.IsInteger(value))
        {
            throw new ConfigException($"'{key}' must be an integer");
        }

        var v = Model.Json.AsLong(value!);
        if (v < low || v > high)
        {
            throw new ConfigException($"'{key}' must be {low}..{high}");
        }

        return (int)v;
    }

    private static bool Bool(JsonNode? value, string key) =>
        value is JsonValue v && v.TryGetValue<bool>(out var b) ? b : throw new ConfigException($"'{key}' must be true or false");

    private static string HexBytes(JsonNode? value, string key)
    {
        var text = PyStr(value).Replace(":", "").Replace(" ", "");
        if (text.Length % 2 != 0 || !text.All(Uri.IsHexDigit))
        {
            throw new ConfigException($"'{key}' must be hex bytes, e.g. C1C2C3C4C5");
        }

        if (text.Length / 2 is < 3 or > 5)
        {
            throw new ConfigException($"'{key}' must be 3 to 5 bytes");
        }

        return text.ToUpperInvariant();
    }

    private static string OneOf(JsonNode? value, string key, IEnumerable<string> allowed, string message)
    {
        if (value is JsonValue v && v.TryGetValue<string>(out var s) && allowed.Contains(s))
        {
            return s;
        }

        throw new ConfigException(message);
    }

    // Validates one value and applies it to the configuration.
    private SnifferConfig Apply(string key, JsonNode? value)
    {
        try
        {
            return key switch
            {
                "adv_channels" => this with { AdvChannels = string.Join(",", Xn297l.ParseAdvHop(PyStr(value))) },
                "dwell_ms" => this with { DwellMs = Int(value, key, 0, 60000) },
                "xn_dwell_ms" => this with { XnDwellMs = Int(value, key, 0, 60000) },
                "rssi_min" => this with { RssiMin = Int(value, key, Xn297l.RssiOff, 0) },
                "only_advertising" => this with { OnlyAdvertising = Bool(value, key) },
                "follow_scan_rsp" => this with { FollowScanRsp = Bool(value, key) },
                "scrambled" => this with { Scrambled = Bool(value, key) },
                "follow" => this with { Follow = Xn297l.ParseFollow(PyStr(value)) },
                "sync_mode" => this with { SyncMode = OneOf(value, key, SyncModes, "'sync_mode' must be 'address', 'promiscuous' or 'raw'") },
                "address" => this with { Address = HexBytes(value, key) },
                "sync" => this with { Sync = HexBytes(value, key) },
                "address_length" => this with { AddressLength = Int(value, key, 3, 5) },
                "payload_length" => this with { PayloadLength = Int(value, key, 0, 64) },
                "channels" => ApplyChannels(PyStr(value)),
                "rate" => this with { Rate = OneOf(value, key, Xn297l.Rates.Keys, "'rate' must be one of " + string.Join(", ", Xn297l.Rates.Keys)) },
                "extra_bytes" => this with { ExtraBytes = Int(value, key, 0, 200) },
                "raw_length" => this with { RawLength = Int(value, key, 1, Xn297l.RawLenMax) },
                _ => throw new ConfigException($"unknown key '{key}'"),
            };
        }
        catch (ProtocolFormatException ex)
        {
            throw new ConfigException(ex.Message);
        }
    }

    private SnifferConfig ApplyChannels(string text)
    {
        Xn297l.ParseChannels(text); // validates, throws ProtocolFormatException
        return this with { Channels = text.Replace(" ", "") };
    }

    /// <summary>
    /// Applies a partial update; throws <see cref="ConfigException"/> and leaves the configuration untouched.
    /// </summary>
    public SnifferConfig Merge(JsonObject updates)
    {
        var valid = new[] { "mode" }.Concat(BleKeys).Concat(XnKeys).ToArray();
        var unknown = updates.Select(p => p.Key).Where(k => !valid.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new ConfigException($"unknown configuration key(s) {PyList(unknown)}; valid keys: {string.Join(", ", valid)}");
        }

        var mode = Mode;
        if (updates.TryGetPropertyValue("mode", out var modeNode))
        {
            mode = OneOf(modeNode, "mode", [ModeBle, ModeXn], "'mode' must be 'ble' or 'xn297l'");
        }

        var foreign = mode == ModeXn ? BleKeys : XnKeys;
        foreach (var (key, _) in updates)
        {
            if (foreign.Contains(key))
            {
                throw new ConfigException($"'{key}' is not valid in mode {mode}");
            }
        }

        var merged = this with { Mode = mode };
        foreach (var (key, value) in updates)
        {
            if (key != "mode")
            {
                merged = merged.Apply(key, value);
            }
        }

        if (mode == ModeXn && merged.SyncMode == "address" && string.IsNullOrEmpty(merged.Address))
        {
            throw new ConfigException("sync_mode 'address' needs an 'address' (3 to 5 hex bytes, TX_ADDR order)");
        }

        return merged;
    }

    /// <summary>
    /// The settings that matter in the current mode, as JSON (for status and configure answers).
    /// </summary>
    public JsonObject Effective()
    {
        var result = new JsonObject { ["mode"] = Mode };
        foreach (var key in Mode == ModeBle ? BleKeys : XnKeys)
        {
            if (Mode == ModeXn && ((key == "address" && SyncMode != "address")
                                   || (key == "address_length" && SyncMode != "promiscuous")
                                   || (key is "sync" or "raw_length" && SyncMode != "raw")))
            {
                continue;
            }

            result[key] = ValueOf(key);
        }

        return result;
    }

    private JsonNode? ValueOf(string key) => key switch
    {
        "adv_channels" => AdvChannels, "dwell_ms" => DwellMs, "rssi_min" => RssiMin, "only_advertising" => OnlyAdvertising,
        "follow_scan_rsp" => FollowScanRsp, "follow" => Follow, "sync_mode" => SyncMode, "address" => Address,
        "address_length" => AddressLength, "payload_length" => PayloadLength, "channels" => Channels,
        "xn_dwell_ms" => XnDwellMs, "rate" => Rate, "scrambled" => Scrambled, "extra_bytes" => ExtraBytes,
        "sync" => Sync, "raw_length" => RawLength,
        _ => throw new InvalidOperationException(key),
    };

    // Sync word, capture length and address/sync length of the XN297L configuration.
    private (byte[] Sync, int CaptureLen, int AddrLen) XnCapture()
    {
        var bodyLen = (PayloadLength != 0 ? PayloadLength : Xn297l.MaxPayload) + 2 + ExtraBytes;
        if (SyncMode == "raw")
        {
            var sync = Convert.FromHexString(Sync);
            return (sync, RawLength, sync.Length);
        }

        if (SyncMode == "address")
        {
            var tx = Convert.FromHexString(Address!);
            return (Xn297l.AddressToOnAir(tx, Scrambled), bodyLen, tx.Length);
        }

        return (Xn297l.Preamble, AddressLength + bodyLen, AddressLength);
    }

    /// <summary>
    /// Firmware commands that go between <c>stop</c> and <c>start</c> for this configuration.
    /// </summary>
    public List<string> BuildCommands()
    {
        if (Mode == ModeBle)
        {
            return
            [
                "mode ble", "bch " + AdvChannels, $"bdwell {DwellMs}", $"brssi {RssiMin}",
                "badv " + (OnlyAdvertising ? "on" : "off"), "brsp " + (FollowScanRsp ? "on" : "off"), "bfollow " + Follow,
            ];
        }

        var (sync, captureLen, _) = XnCapture();
        return
        [
            "mode xn297l", "sync " + Convert.ToHexString(sync), $"len {Math.Min(captureLen, 250)}", "ch " + Channels,
            $"dwell {XnDwellMs}", $"rate {Rate}",
        ];
    }

    /// <summary>
    /// Decoder context for frames captured under this configuration.
    /// </summary>
    public DecodeContext ToDecodeContext(int gen)
    {
        if (Mode == ModeBle)
        {
            return new DecodeContext(Gen: gen, Mode: ModeBle);
        }

        var (_, _, addrLen) = XnCapture();
        var raw = SyncMode == "raw";
        return new DecodeContext(gen, ModeXn, addrLen, raw ? 0 : PayloadLength, Scrambled, SyncMode == "promiscuous", raw,
            Xn297l.Rates[Rate]);
    }
}
