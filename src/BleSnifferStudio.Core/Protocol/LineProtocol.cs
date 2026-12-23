// Line protocol of the sniffer dongle firmware (host side, no I/O); port of protocol.py.
//
//   P <t_us> <ch> <rssi> <hex>                          one XN297L / raw capture
//   B <t_us> <ch> <rssi> <phy> <flags> <evt> <hex>      one BLE packet
//   I drop n=<count>                                    reports lost inside the dongle
//   I conn new|upd|lost key=value ...                   state of the followed connection
//   I version=... mode=... caps=... state=...           answer of the "info" command
//
// Every parser returns null for a malformed line: the host must tolerate garbage and unknown lines.

using System.Globalization;

namespace BleSnifferStudio.Protocol;

/// <summary>
/// One <c>B</c> line of the firmware.
/// </summary>
/// <param name="TUs">Device time of the packet start (u32, wraps after about 71.6 minutes).</param>
/// <param name="Channel">BLE channel index 0..39.</param>
/// <param name="Rssi">dBm.</param>
/// <param name="Phy">1 = 1M, 2 = 2M, 3/4 = coded.</param>
/// <param name="Flags">Report flag bits.</param>
/// <param name="Evt">Connection event counter (0 for advertising).</param>
/// <param name="Data">Access address + header + payload + CRC, de-whitened.</param>
public sealed record BlePacket(long TUs, int Channel, int Rssi, int Phy, int Flags, int Evt, byte[] Data)
{
    /// <summary>
    /// True if the dongle's hardware CRC check passed.
    /// </summary>
    public bool CrcOk => (Flags & LineProtocol.FlagCrcOk) != 0;
}

/// <summary>
/// One <c>P</c> line of the firmware (XN297L or raw capture).
/// </summary>
/// <param name="TUs">Device time (u32, wraps).</param>
/// <param name="Channel">RF channel = MHz - 2400.</param>
/// <param name="Rssi">dBm.</param>
/// <param name="Data">Sync word + captured bytes.</param>
public sealed record XnPacket(long TUs, int Channel, int Rssi, byte[] Data);

/// <summary>
/// A parsed <c>I conn</c> line: the event kind (new, upd, lost) and its key/value fields.
/// </summary>
/// <param name="Kind">new, upd or lost.</param>
/// <param name="Fields">Raw text fields; numbers stay strings.</param>
public sealed record ConnLine(string Kind, Dictionary<string, string> Fields);

/// <summary>
/// Parsers for the text lines of the firmware.
/// </summary>
public static class LineProtocol
{
    /// <summary>
    /// Report flag: hardware CRC ok.
    /// </summary>
    public const int FlagCrcOk = 0x01;

    /// <summary>
    /// Report flag: slave to master direction.
    /// </summary>
    public const int FlagDirS2M = 0x02;

    /// <summary>
    /// Report flag: data channel packet of a followed connection.
    /// </summary>
    public const int FlagData = 0x04;

    /// <summary>
    /// Report flag: first packet of a connection event.
    /// </summary>
    public const int FlagAnchor = 0x20;

    /// <summary>
    /// Report flag: a packet of the event was probably missed.
    /// </summary>
    public const int FlagGap = 0x40;

    private static string[] Tokens(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static bool Int(string text, out long value) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    private static bool Hex(string text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length % 2 != 0 || !text.All(Uri.IsHexDigit))
        {
            return false;
        }

        bytes = Convert.FromHexString(text);
        return true;
    }

    /// <summary>
    /// Parses "B &lt;t_us&gt; &lt;ch&gt; &lt;rssi&gt; &lt;phy&gt; &lt;flags&gt; &lt;evt&gt; &lt;hex&gt;" or returns null.
    /// </summary>
    public static BlePacket? ParseBleLine(string line)
    {
        var p = Tokens(line);
        if (p.Length != 8 || p[0] != "B" || !Int(p[1], out var t) || !Int(p[2], out var ch) || !Int(p[3], out var rssi)
            || !Int(p[4], out var phy) || !long.TryParse(p[5], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var flags)
            || !Int(p[6], out var evt) || !Hex(p[7], out var data))
        {
            return null;
        }

        if (ch is < 0 or > 39 || data.Length < 4 + 2 + 3)
        {
            return null;
        }

        return new BlePacket(t, (int)ch, (int)rssi, (int)phy, (int)flags, (int)evt, data);
    }

    /// <summary>
    /// Parses "P &lt;t_us&gt; &lt;ch&gt; &lt;rssi&gt; &lt;hex&gt;" or returns null.
    /// </summary>
    public static XnPacket? ParsePacketLine(string line)
    {
        var p = Tokens(line);
        if (p.Length != 5 || p[0] != "P" || !Int(p[1], out var t) || !Int(p[2], out var ch) || !Int(p[3], out var rssi)
            || !Hex(p[4], out var data))
        {
            return null;
        }

        return new XnPacket(t, (int)ch, (int)rssi, data);
    }

    /// <summary>
    /// Parses an "I key=value ..." line into a dictionary (tokens without '=' are ignored), or null.
    /// </summary>
    public static Dictionary<string, string>? ParseInfoLine(string line)
    {
        if (!line.StartsWith("I ", StringComparison.Ordinal))
        {
            return null;
        }

        var info = new Dictionary<string, string>();
        foreach (var token in Tokens(line[2..]))
        {
            var eq = token.IndexOf('=');
            if (eq >= 0)
            {
                info[token[..eq]] = token[(eq + 1)..];
            }
        }

        return info;
    }

    /// <summary>
    /// Parses "I conn new|upd|lost key=value ..." or returns null.
    /// </summary>
    public static ConnLine? ParseConnLine(string line)
    {
        var t = Tokens(line);
        if (t.Length < 3 || t[0] != "I" || t[1] != "conn" || t[2] is not ("new" or "upd" or "lost"))
        {
            return null;
        }

        var fields = new Dictionary<string, string>();
        foreach (var token in t.Skip(3))
        {
            var eq = token.IndexOf('=');
            if (eq >= 0)
            {
                fields[token[..eq]] = token[(eq + 1)..];
            }
        }

        return new ConnLine(t[2], fields);
    }

    /// <summary>
    /// Parses "I drop n=&lt;count&gt;" and returns the count, or null if it is not such a line.
    /// </summary>
    public static int? ParseDropLine(string line)
    {
        if (!line.StartsWith("I drop", StringComparison.Ordinal))
        {
            return null;
        }

        var info = ParseInfoLine(line);
        return info != null && info.TryGetValue("n", out var n) && int.TryParse(n, NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var count) ? count : null;
    }

    /// <summary>
    /// Decimal field of a connection line (the default if missing or malformed).
    /// </summary>
    public static long ConnInt(Dictionary<string, string> fields, string key, long defaultValue = 0) =>
        fields.TryGetValue(key, out var text) && Int(text, out var v) ? v : defaultValue;
}

/// <summary>
/// Converts the wrapping 32 bit microsecond device time into a growing counter. As long as consecutive
/// timestamps are less than half a period apart the unwrapped value is monotonic.
/// </summary>
public sealed class TimeUnwrapper
{
    private long? _last;

    /// <summary>
    /// Returns the unwrapped value for the raw 32 bit device time.
    /// </summary>
    public long Unwrap(long tUs)
    {
        if (_last is null)
        {
            _last = tUs;
            return tUs;
        }

        var rawLast = _last.Value & 0xFFFFFFFFL;
        // signed 32 bit difference to the previous raw value
        var delta = (((tUs - rawLast + 0x80000000L) & 0xFFFFFFFFL)) - 0x80000000L;
        _last += delta;
        return _last.Value;
    }
}
