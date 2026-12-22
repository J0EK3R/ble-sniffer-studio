// XN297L helpers: scrambler, CRC, frame decoding, option parsers and the pseudo header (port of xn297l.py).
// All byte values are in on-air order, MSB first, as described in Chips/XN297L.md of the sniffer tools.

using System.Buffers.Binary;

namespace BleSnifferStudio.Protocol;

/// <summary>
/// A text value (channel list, address, ...) is malformed; the message tells the user how to fix it.
/// </summary>
public sealed class ProtocolFormatException(string message) : FormatException(message);

/// <summary>
/// Result of decoding one XN297L frame.
/// </summary>
/// <param name="AddressTx">Address in TX_ADDR order.</param>
/// <param name="Payload">Payload bytes as written to the FIFO.</param>
/// <param name="PayloadLen">Payload length.</param>
/// <param name="CrcRx">CRC found in the frame.</param>
/// <param name="CrcCalc">CRC calculated over address and payload.</param>
/// <param name="CrcOk">True if both CRCs are equal.</param>
public sealed record XnDecoded(byte[] AddressTx, byte[] Payload, int PayloadLen, int CrcRx, int CrcCalc, bool CrcOk);

/// <summary>
/// Pure XN297L functions.
/// </summary>
public static class Xn297l
{
    /// <summary>
    /// Fixed XN297L preamble, never scrambled.
    /// </summary>
    public static readonly byte[] Preamble = [0x71, 0x0F, 0x55];

    /// <summary>
    /// Normal mode payload limit.
    /// </summary>
    public const int MaxPayload = 32;

    /// <summary>
    /// pcap link type DLT_USER0, used for XN297L captures.
    /// </summary>
    public const int LinkTypeUser0 = 147;

    /// <summary>
    /// Firmware limit for the bytes after the sync word of a raw capture.
    /// </summary>
    public const int RawLenMax = 250;

    /// <summary>
    /// "No RSSI filter" (also the firmware default).
    /// </summary>
    public const int RssiOff = -127;

    private const int ChannelMax = 100, ChannelListMax = 84;

    /// <summary>
    /// Data rate names mapped to the index used in the pseudo header.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> Rates = new Dictionary<string, int>
    {
        ["nrf1m"] = 0, ["nrf2m"] = 1, ["ble1m"] = 2,
    };

    private static readonly int[] AdvChannels = [37, 38, 39];

    // Scramble sequence long enough for the maximum capture (sync + 250 bytes).
    private static readonly byte[] Scramble = ScrambleTable(256);

    /// <summary>
    /// Reverses the bit order of one byte.
    /// </summary>
    public static byte Rev8(int b)
    {
        var r = 0;
        for (var i = 0; i < 8; i++)
        {
            r = (r << 1) | ((b >> i) & 1);
        }

        return (byte)r;
    }

    /// <summary>
    /// XN297L scramble sequence as MSB-first bytes (E3 B1 4B EA 85 BC ...): 7-bit LFSR x^7 + x^4 + 1 initialised
    /// to all ones; the output bits are collected LSB first and the byte is bit-reversed.
    /// </summary>
    public static byte[] ScrambleTable(int length)
    {
        Span<int> lfsr = [1, 1, 1, 1, 1, 1, 1];
        var output = new byte[length];
        for (var n = 0; n < length; n++)
        {
            var value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                var v3 = lfsr[3];
                var v6 = lfsr[6];
                lfsr[3] = lfsr[2];
                lfsr[2] = lfsr[1];
                lfsr[1] = lfsr[0];
                lfsr[0] = v6;
                lfsr[6] = lfsr[5];
                lfsr[5] = lfsr[4];
                lfsr[4] = v3 ^ v6;
                value |= lfsr[0] << bit;
            }

            output[n] = Rev8(value);
        }

        return output;
    }

    /// <summary>
    /// CRC-16/CCITT, poly 0x1021, init 0xFFFF, MSB first, final XOR 0xFFFF.
    /// </summary>
    public static int Crc16Genibus(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFF;
        foreach (var b in data)
        {
            crc ^= b << 8;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1;
                crc &= 0xFFFF;
            }
        }

        return crc ^ 0xFFFF;
    }

    /// <summary>
    /// Removes the scrambler from on-air bytes that start at the address.
    /// </summary>
    public static byte[] Descramble(ReadOnlySpan<byte> data, bool scrambled)
    {
        var result = data.ToArray();
        if (!scrambled)
        {
            return result;
        }

        for (var i = 0; i < result.Length && i < Scramble.Length; i++)
        {
            result[i] ^= Scramble[i];
        }

        return result;
    }

    /// <summary>
    /// Converts an address in TX_ADDR (SPI write) order to its on-air form: reversed, then scrambled.
    /// Example: C1 C2 C3 C4 C5 becomes 26 75 88 28 44.
    /// </summary>
    public static byte[] AddressToOnAir(ReadOnlySpan<byte> txAddr, bool scrambled)
    {
        var onAir = txAddr.ToArray();
        Array.Reverse(onAir);
        return scrambled ? Descramble(onAir, true) : onAir; // XOR with the same sequence in both directions
    }

    /// <summary>
    /// Decodes on-air bytes that start with the first address byte.
    /// </summary>
    /// <param name="raw">On-air bytes (address first).</param>
    /// <param name="addrLen">Address length 3, 4 or 5.</param>
    /// <param name="payloadLen">Known payload length, or 0 to search the length via CRC.</param>
    /// <param name="scrambled">Scrambler enabled on the transmitter.</param>
    /// <returns>The decoded frame, or null if no payload length with a valid CRC was found.</returns>
    public static XnDecoded? DecodeFrame(ReadOnlySpan<byte> raw, int addrLen, int payloadLen, bool scrambled)
    {
        var plain = Descramble(raw, scrambled);
        var maxLen = raw.Length - addrLen - 2;
        IEnumerable<int> candidates = payloadLen > 0
            ? (payloadLen <= maxLen ? [payloadLen] : [])
            : Enumerable.Range(1, Math.Max(0, Math.Min(maxLen, 64)));
        foreach (var plen in candidates)
        {
            var crcRx = (plain[addrLen + plen] << 8) | plain[addrLen + plen + 1];
            var crcCalc = Crc16Genibus(plain.AsSpan(0, addrLen + plen));
            if (crcCalc == crcRx || payloadLen > 0)
            {
                var address = plain.AsSpan(0, addrLen).ToArray();
                Array.Reverse(address);
                var payload = new byte[plen];
                for (var i = 0; i < plen; i++)
                {
                    payload[i] = Rev8(plain[addrLen + i]); // payload bytes are sent LSB first
                }

                return new XnDecoded(address, payload, plen, crcRx, crcCalc, crcCalc == crcRx);
            }
        }

        return null;
    }

    /// <summary>
    /// Builds the on-air bytes of a frame (the inverse of <see cref="DecodeFrame"/>): address in TX_ADDR order,
    /// payload as written to the FIFO, scrambled, optionally preceded by the preamble (promiscuous capture).
    /// </summary>
    public static byte[] EncodeFrame(ReadOnlySpan<byte> txAddr, ReadOnlySpan<byte> payload, bool scrambled, bool withPreamble)
    {
        var body = new byte[txAddr.Length + payload.Length];
        for (var i = 0; i < txAddr.Length; i++)
        {
            body[i] = txAddr[txAddr.Length - 1 - i]; // on-air address is sent MSByte first
        }

        for (var i = 0; i < payload.Length; i++)
        {
            body[txAddr.Length + i] = Rev8(payload[i]); // payload bytes are sent LSB first
        }

        var crc = Crc16Genibus(body);
        var plain = (byte[])[.. body, (byte)(crc >> 8), (byte)(crc & 0xFF)];
        var onAir = Descramble(plain, scrambled); // XOR with the same sequence in both directions
        return withPreamble ? [.. Preamble, .. onAir] : onAir;
    }

    /// <summary>
    /// Parses and validates an RF channel list like the firmware command <c>ch</c>: single channels and ranges
    /// n-m, comma separated ("2,26,80", "0-83"); channel = MHz - 2400, 0..100, at most 84 entries.
    /// </summary>
    public static List<int> ParseChannels(string text)
    {
        var channels = new List<int>();
        foreach (var raw in text.Split(','))
        {
            var entry = raw.Trim();
            if (entry.Length == 0)
            {
                throw new ProtocolFormatException($"channel list '{text}' has an empty entry (example: 2,26,80 or 0-83)");
            }

            var dash = entry.IndexOf('-');
            var firstS = (dash < 0 ? entry : entry[..dash]).Trim();
            var lastS = dash < 0 ? "" : entry[(dash + 1)..].Trim();
            if (!IsDigits(firstS) || (dash >= 0 && !IsDigits(lastS)))
            {
                throw new ProtocolFormatException($"'{entry}' is not a channel or range n-m (example: 2,26,80 or 0-83)");
            }

            var first = ParseSmall(firstS);
            var last = dash >= 0 ? ParseSmall(lastS) : first;
            if (first > ChannelMax || last > ChannelMax)
            {
                throw new ProtocolFormatException($"'{entry}': channels must be 0..{ChannelMax} (MHz - 2400)");
            }

            if (last < first)
            {
                throw new ProtocolFormatException($"'{entry}': range must be n-m with n <= m");
            }

            channels.AddRange(Enumerable.Range(first, last - first + 1));
            if (channels.Count > ChannelListMax)
            {
                throw new ProtocolFormatException($"channel list has more than {ChannelListMax} entries (firmware limit)");
            }
        }

        return channels;
    }

    /// <summary>
    /// Strips the preamble in promiscuous mode so the frame starts at the address; raw captures stay unchanged.
    /// </summary>
    public static byte[] FrameBytes(byte[] data, bool promiscuous, bool raw)
    {
        if (raw)
        {
            return data;
        }

        if (promiscuous && data.AsSpan().StartsWith(Preamble))
        {
            return data[Preamble.Length..];
        }

        return data;
    }

    /// <summary>
    /// Builds the 12 byte pseudo header that precedes every XN297L frame in capture files
    /// (version, flags, RF channel, RSSI, address length, payload length, rate, reserved, device time).
    /// </summary>
    public static byte[] PseudoHeader(DecodeContext ctx, int channel, int rssi, long deviceUs)
    {
        var flags = (ctx.Scrambled ? 1 : 0) | (ctx.Promiscuous ? 2 : 0) | (ctx.Raw ? 4 : 0);
        var result = new byte[12];
        result[0] = 1;
        result[1] = (byte)flags;
        result[2] = (byte)channel;
        result[3] = (byte)(sbyte)Math.Clamp(rssi, -128, 127);
        result[4] = (byte)ctx.AddrLen;
        result[5] = (byte)ctx.PayloadLen;
        result[6] = (byte)ctx.Rate;
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)(deviceUs & 0xFFFFFFFF));
        return result;
    }

    /// <summary>
    /// Parses the advertising channel hop list, e.g. "37,38,39" or "39,37" (each channel at most once).
    /// </summary>
    public static List<int> ParseAdvHop(string text)
    {
        var channels = new List<int>();
        foreach (var raw in text.Split(','))
        {
            var entry = raw.Trim();
            if (!IsDigits(entry) || !AdvChannels.Contains(ParseSmall(entry)))
            {
                throw new ProtocolFormatException($"'{entry}' is not an advertising channel; use 37, 38 and 39, e.g. 37,38,39");
            }

            var value = ParseSmall(entry);
            if (channels.Contains(value))
            {
                throw new ProtocolFormatException($"advertising channel {entry} is listed twice");
            }

            channels.Add(value);
        }

        return channels;
    }

    /// <summary>
    /// Validates a device to follow and returns the argument of the firmware command <c>bfollow</c>:
    /// "AA:BB:CC:DD:EE:FF" (colons optional) optionally followed by ",0" or ",1"; "", "off" and "all" give "off".
    /// </summary>
    public static string ParseFollow(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Equals("off", StringComparison.OrdinalIgnoreCase)
            || text.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return "off";
        }

        var comma = text.IndexOf(',');
        var address = comma < 0 ? text : text[..comma];
        var addrType = comma < 0 ? "" : text[(comma + 1)..].Trim();
        var digits = address.Trim().Replace(":", "");
        if (digits.Length != 12 || !digits.All(Uri.IsHexDigit) || addrType is not ("" or "0" or "1"))
        {
            throw new ProtocolFormatException(
                $"'{text}' is not a device address; use AA:BB:CC:DD:EE:FF optionally followed by ,0 (public) or ,1 (random)");
        }

        return digits.ToUpperInvariant() + (addrType.Length > 0 ? "," + addrType : "");
    }

    /// <summary>
    /// Parses an RSSI threshold in dBm (-127 ... 0, -127 = filter off).
    /// </summary>
    public static int ParseRssi(string text)
    {
        if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            throw new ProtocolFormatException($"RSSI filter '{text}' is not a number (-127 ... 0 dBm)");
        }

        if (value is < RssiOff or > 0)
        {
            throw new ProtocolFormatException($"RSSI filter {value} out of range (-127 ... 0 dBm)");
        }

        return value;
    }

    private static bool IsDigits(string s) => s.Length > 0 && s.All(c => c is >= '0' and <= '9');

    // Parses a digit string without overflowing on absurdly long input (anything above 9999 is "too large" anyway).
    private static int ParseSmall(string digits)
    {
        var trimmed = digits.TrimStart('0');
        return trimmed.Length == 0 ? 0 : trimmed.Length > 4 ? 9999 : int.Parse(trimmed);
    }
}
