// Decoder of the RF payload carried in the advertising data of the supported controllers.
//
// The sender builds the advertising data so that, after the radio's own whitening on channel 37, a frame of a 2.4 GHz
// remote-control chip appears on air. The payload therefore is a work buffer of
//   header (3) | seed (5, bit inverted, reversed) | data | CRC16 (low byte first, as the documented vectors show)
// that was whitened twice with a 7 bit LFSR: first over seed + data + CRC with context value 1, then over the whole
// buffer (including the leading padding of `headerOffset` bytes) with context value 2. Decoding repeats the two
// passes in reverse order. This is a public obfuscation of a remote control, not link layer encryption.

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Result of decoding one payload.
/// </summary>
/// <param name="Data">The datagram bytes (command, device id, data, trailer).</param>
/// <param name="StoredCrc">CRC16 found in the payload.</param>
/// <param name="ComputedCrc">CRC16 computed over seed and datagram.</param>
/// <param name="SeedOk">True when the decoded seed bytes equal the expected remote address (strong sign that the parameters are right).</param>
public sealed record DecodedPayload(byte[] Data, ushort StoredCrc, ushort ComputedCrc, bool SeedOk)
{
    /// <summary>
    /// True when the stored and the computed CRC agree.
    /// </summary>
    public bool CrcOk => StoredCrc == ComputedCrc;
}

/// <summary>
/// Whitening, bit reversal and CRC of the payload format.
/// </summary>
public static class AdvPayloadCodec
{
    /// <summary>
    /// Bytes of the header in front of the seed.
    /// </summary>
    public const int HeaderLength = 3;

    /// <summary>
    /// First whitening context value (all supported controllers).
    /// </summary>
    public const byte Ctx1 = 0x3F;

    /// <summary>
    /// Seed (remote address) of the MouldKing family; other protocols pass their own.
    /// </summary>
    public static readonly byte[] DefaultSeed = [0xC1, 0xC2, 0xC3, 0xC4, 0xC5];

    /// <summary>
    /// Bytes a payload occupies for a datagram of <paramref name="dataLength"/> bytes.
    /// </summary>
    /// <param name="dataLength">Datagram length.</param>
    /// <param name="seedLength">Length of the seed (remote address); the default seed has 5 bytes.</param>
    public static int PayloadLength(int dataLength, int seedLength = 5) => HeaderLength + seedLength + dataLength + 2;

    /// <summary>
    /// Decodes <paramref name="payload"/>; returns null when it is shorter than the layout needs.
    /// </summary>
    /// <param name="payload">The bytes from the advertising data.</param>
    /// <param name="headerOffset">Position of the header in the whitening sequence (differs per frame shape).</param>
    /// <param name="dataLength">Datagram length (8 or 10).</param>
    /// <param name="ctx2">Second whitening context value.</param>
    /// <param name="seed">Seed (remote address) of the protocol; the MouldKing seed when null.</param>
    public static DecodedPayload? Decode(ReadOnlySpan<byte> payload, int headerOffset, int dataLength, byte ctx2, byte[]? seed = null)
    {
        seed ??= DefaultSeed;
        var length = PayloadLength(dataLength, seed.Length);
        if (payload.Length < length || headerOffset < 0)
        {
            return null;
        }

        var seedOffset = headerOffset + HeaderLength;
        var dataOffset = seedOffset + seed.Length;
        var crcOffset = dataOffset + dataLength;
        var buffer = new byte[crcOffset + 2];
        payload[..length].CopyTo(buffer.AsSpan(headerOffset));
        Whiten(buffer.AsSpan(), ctx2); // undo pass 2 (whole buffer)
        Whiten(buffer.AsSpan(seedOffset, seed.Length + dataLength + 2), Ctx1); // undo pass 1
        var data = buffer.AsSpan(dataOffset, dataLength).ToArray();
        var seedOk = true;
        for (var i = 0; i < seed.Length; i++)
        {
            seedOk &= buffer[seedOffset + i] == Invert8(seed[seed.Length - 1 - i]);
        }

        return new DecodedPayload(data, (ushort)(buffer[crcOffset] | (buffer[crcOffset + 1] << 8)), Crc16(data, seed), seedOk);
    }

    /// <summary>
    /// CRC16 (polynomial 0x1021, start 0xFFFF): the seed in reverse order as it is, then every datagram byte bit-reversed;
    /// the result is bit-reversed and inverted.
    /// </summary>
    public static ushort Crc16(ReadOnlySpan<byte> data, byte[]? seed = null)
    {
        seed ??= DefaultSeed;
        var crc = 0xFFFF;
        for (var i = seed.Length - 1; i >= 0; i--)
        {
            crc = Step(crc, seed[i]);
        }

        foreach (var b in data)
        {
            crc = Step(crc, Invert8(b));
        }

        return (ushort)(Invert16(crc) ^ 0xFFFF);
    }

    private static int Step(int crc, byte value)
    {
        crc ^= value << 8;
        for (var bit = 0; bit < 8; bit++)
        {
            crc = (crc & 0x8000) == 0 ? (crc << 1) & 0xFFFF : ((crc << 1) ^ 0x1021) & 0xFFFF;
        }

        return crc;
    }

    // XORs the bytes with the LFSR stream (least significant bit first); the operation is its own inverse.
    private static void Whiten(Span<byte> data, byte context)
    {
        // 7 bit shift register: [0] is always 1 at the start, [1..6] are the bits 5..0 of the context value
        Span<int> r = [1, (context >> 5) & 1, (context >> 4) & 1, (context >> 3) & 1, (context >> 2) & 1, (context >> 1) & 1, context & 1];
        for (var i = 0; i < data.Length; i++)
        {
            var result = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                var (v3, v6) = (r[3], r[6]);
                (r[3], r[2], r[1], r[0], r[6], r[5]) = (r[2], r[1], r[0], r[6], r[5], r[4]);
                r[4] = v3 ^ v6;
                result |= (r[0] ^ ((data[i] >> bit) & 1)) << bit;
            }

            data[i] = (byte)result;
        }
    }

    private static byte Invert8(byte value)
    {
        var result = 0;
        for (var i = 0; i < 8; i++)
        {
            result |= ((value >> i) & 1) << (7 - i);
        }

        return (byte)result;
    }

    private static int Invert16(int value)
    {
        var result = 0;
        for (var i = 0; i < 16; i++)
        {
            result |= ((value >> i) & 1) << (15 - i);
        }

        return result;
    }
}
