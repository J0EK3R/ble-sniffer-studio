// Frame model: one decoded record of the capture stream (packet, marker or connection event).

using System.Text.Json.Nodes;
using BleSnifferStudio.Protocol;

namespace BleSnifferStudio.Model;

/// <summary>
/// Frame kinds as they appear in the JSON <c>k</c> field and in filters.
/// </summary>
public static class FrameKinds
{
    /// <summary>
    /// BLE packet (advertising or data channel).
    /// </summary>
    public const string Ble = "ble";

    /// <summary>
    /// XN297L or raw capture.
    /// </summary>
    public const string Xn = "xn";

    /// <summary>
    /// Marker inserted by the user.
    /// </summary>
    public const string Mark = "mark";

    /// <summary>
    /// Connection event or dongle drop report.
    /// </summary>
    public const string Conn = "conn";

    /// <summary>
    /// All kinds in documentation order.
    /// </summary>
    public static readonly string[] All = [Ble, Xn, Mark, Conn];
}

/// <summary>
/// One record of the capture stream. Created by the decoder (reader thread), stored in the ring buffer and
/// treated as immutable after <see cref="Seq"/> was assigned.
/// </summary>
public sealed class Frame
{
    /// <summary>
    /// Compact detail level of the JSON shape.
    /// </summary>
    public const string DetailCompact = "compact";

    /// <summary>
    /// Full detail level: all decoded fields plus timestamps and flags.
    /// </summary>
    public const string DetailFull = "full";

    /// <summary>
    /// Hex-only detail level (seq, t, d, hex).
    /// </summary>
    public const string DetailHex = "hex";

    /// <summary>
    /// Valid detail levels.
    /// </summary>
    public static readonly string[] Details = [DetailCompact, DetailFull, DetailHex];

    /// <summary>
    /// Default number of hex bytes per frame in JSON.
    /// </summary>
    public const int HexBytesDefault = 48;

    /// <summary>
    /// Maximum number of hex bytes per frame in JSON.
    /// </summary>
    public const int HexBytesMax = 300;

    // Decoded fields that appear in the compact shape (full adds all others).
    private static readonly HashSet<string> CompactFields =
        ["pdu", "adv", "name", "dir", "evt", "ll", "aa", "anchor", "gap", "addr", "payload", "sync", "raw"];

    /// <summary>
    /// "ble", "xn", "mark" or "conn".
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// UTC epoch microseconds (host clock mapped through the device clock).
    /// </summary>
    public long TsUs { get; init; }

    /// <summary>
    /// Unwrapped device time in microseconds.
    /// </summary>
    public long DevUs { get; init; }

    /// <summary>
    /// Timebase epoch; increments when the device clock is re-anchored.
    /// </summary>
    public int Epoch { get; init; }

    /// <summary>
    /// Configuration generation the frame was received under.
    /// </summary>
    public int Gen { get; init; }

    /// <summary>
    /// BLE channel index 0..39 or XN297L RF channel (MHz - 2400).
    /// </summary>
    public int? Channel { get; set; }

    /// <summary>
    /// Signal strength in dBm.
    /// </summary>
    public int? Rssi { get; set; }

    /// <summary>
    /// CRC result; null for markers and connection events.
    /// </summary>
    public bool? CrcOk { get; set; }

    /// <summary>
    /// Firmware flag bits (BLE).
    /// </summary>
    public int Flags { get; set; }

    /// <summary>
    /// BLE PHY as reported by the firmware.
    /// </summary>
    public int Phy { get; set; } = 1;

    /// <summary>
    /// BLE: access address + PDU + CRC; XN297L: on-air bytes starting at the address.
    /// </summary>
    public byte[] Data { get; set; } = [];

    /// <summary>
    /// Searchable body: BLE header + payload, XN297L payload, raw capture bytes.
    /// </summary>
    public byte[] Pdu { get; set; } = [];

    /// <summary>
    /// Decoded fields in output order.
    /// </summary>
    public FieldBag Decoded { get; set; } = new();

    /// <summary>
    /// Label of a marker.
    /// </summary>
    public string? Label { get; set; }

    /// <summary>
    /// Fields of a connection event.
    /// </summary>
    public FieldBag? Info { get; set; }

    /// <summary>
    /// Decode context the frame was decoded with (needed for the XN297L pseudo header).
    /// </summary>
    public DecodeContext? Ctx { get; init; }

    /// <summary>
    /// Result of the ingest analysis (connection, reassembly, request matching); null when there is nothing to say.
    /// Set once on the reader thread before the frame is stored, never changed afterwards.
    /// </summary>
    public Dissection.LinkAnnotation? Link { get; internal set; }

    /// <summary>
    /// Id of the dongle that captured the frame; null with a single dongle and for markers (host frames).
    /// </summary>
    public string? Dongle { get; set; }

    /// <summary>
    /// Sequence number assigned by the ring buffer (starts at 1).
    /// </summary>
    public long Seq { get; internal set; }

    /// <summary>
    /// UTC epoch milliseconds.
    /// </summary>
    public long TMs => TsUs / 1000;

    /// <summary>
    /// The fields a <c>where</c> filter can match: connection event fields for events, decoded fields otherwise.
    /// </summary>
    public FieldBag MatchFields => Kind == FrameKinds.Conn ? Info ?? new FieldBag() : Decoded;

    /// <summary>
    /// Returns the JSON object of this frame for the given detail level (key order identical to the Python bridge).
    /// </summary>
    public JsonObject ToJson(string detail = DetailCompact, int hexBytes = HexBytesDefault)
    {
        if (Kind == FrameKinds.Mark)
        {
            return new JsonObject { ["seq"] = Seq, ["k"] = FrameKinds.Mark, ["t"] = TMs, ["label"] = Label };
        }

        if (Kind == FrameKinds.Conn)
        {
            var conn = new JsonObject { ["seq"] = Seq, ["k"] = FrameKinds.Conn, ["t"] = TMs };
            AddDongle(conn);
            foreach (var (key, value) in Info ?? new FieldBag())
            {
                conn[key] = Json.FromObject(value);
            }

            return conn;
        }

        hexBytes = Math.Clamp(hexBytes, 0, HexBytesMax);
        var hex = Convert.ToHexString(Data.AsSpan(0, Math.Min(hexBytes, Data.Length)));
        var json = new JsonObject { ["seq"] = Seq, ["t"] = TMs };
        AddDongle(json);
        json["d"] = DevUs;
        if (detail == DetailHex)
        {
            json["hex"] = hex;
            return json;
        }

        json["k"] = Kind;
        json["ch"] = Channel;
        json["rssi"] = Rssi;
        json["crc"] = CrcOk == true ? 1 : 0;
        foreach (var (key, value) in Decoded)
        {
            if (detail == DetailFull || CompactFields.Contains(key))
            {
                json[key] = Json.FromObject(value);
            }
        }

        if (detail == DetailFull)
        {
            json["ts_us"] = TsUs;
            json["epoch"] = Epoch;
            json["flags"] = Flags;
        }

        json["hex"] = hex;
        json["n"] = Data.Length;
        return json;
    }

    // The source dongle follows the time (only when there is one; single dongle setups keep the classic shape).
    private void AddDongle(JsonObject json)
    {
        if (Dongle is not null)
        {
            json["dongle"] = Dongle;
        }
    }
}
