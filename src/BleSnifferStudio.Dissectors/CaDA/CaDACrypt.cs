// The channel block cipher of the CaDA RaceCar (revision 1) and its inverse.
//
// The 8 byte channel block of a control telegram is scrambled in three steps that depend on the first block byte (the
// 16 bit random value is transmitted with the telegram, so it acts as the key):
//   1. nibble swaps, selected by the bits of block byte 0;
//   2. bytes 2..7 are XORed with (byte 1 xor 0x69);
//   3. every byte is replaced through a 64 entry table (index = byte / 4, the low two bits are kept).
// Every swap exchanges two nibbles and is therefore its own inverse. Decryption undoes the steps in reverse order.
// The steps and the table follow the public protocol documentation.

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Decryption of the CaDA channel block.
/// </summary>
public static class CaDACrypt
{
    // Substitution table: index = byte / 4.
    private static readonly byte[] SwitchSheet =
    [
        0xF4, 0xA8, 0xA0, 0x8C, 0x28, 0xEC, 0x44, 0x00, 0x6C, 0x48, 0x24, 0x98, 0xD4, 0x9C, 0x0C, 0xAC,
        0xA4, 0xBC, 0xCC, 0x80, 0x38, 0xE8, 0x5C, 0x1C, 0x94, 0xB0, 0xC8, 0x54, 0x34, 0x08, 0x74, 0xF0,
        0xDC, 0x14, 0xC4, 0xC0, 0x50, 0x18, 0x64, 0x7C, 0x70, 0x78, 0x88, 0x90, 0x58, 0x2C, 0xF8, 0x84,
        0x30, 0x68, 0x60, 0x04, 0x40, 0x4C, 0xE0, 0xB8, 0xD8, 0xFC, 0x20, 0x10, 0xE4, 0x3C, 0xD0, 0xB4,
    ];

    // Swaps in encryption order: the bit of block byte 0 that selects it, then (byte, high nibble?) of both sides.
    private static readonly (int Bit, int A, bool AHigh, int B, bool BHigh)[] Swaps =
    [
        (0x01, 2, false, 6, false),
        (0x02, 2, true, 5, false),
        (0x04, 3, false, 4, true),
        (0x08, 3, true, 4, false),
        (0x10, 5, true, 7, true),
        (0x20, 6, true, 7, false),
        (0x40, 2, false, 3, true),
        (0x80, 2, true, 3, false),
    ];

    // Inverse of the substitution: byte value (without its low two bits) -> table index.
    private static readonly byte[] Inverse = BuildInverse();

    /// <summary>
    /// Decrypts an 8 byte channel block.
    /// </summary>
    /// <param name="block">The encrypted block (telegram bytes 8 to 15).</param>
    /// <returns>The clear block, or null when <paramref name="block"/> is not 8 bytes long or a byte cannot come out of the substitution.</returns>
    public static byte[]? Decrypt(ReadOnlySpan<byte> block)
    {
        if (block.Length != 8)
        {
            return null;
        }

        var d = new byte[8];
        for (var i = 0; i < 8; i++)
        {
            var index = Inverse[block[i] >> 2];
            if (index == 0xFF)
            {
                return null; // the value is not a table entry: not a block produced by the cipher
            }

            d[i] = (byte)((index << 2) | (block[i] & 3)); // undo step 3
        }

        for (var i = 2; i < 8; i++)
        {
            d[i] ^= (byte)(d[1] ^ 0x69); // undo step 2
        }

        for (var i = Swaps.Length - 1; i >= 0; i--)
        {
            if ((d[0] & Swaps[i].Bit) != 0)
            {
                Swap(d, Swaps[i]); // undo step 1 in reverse order
            }
        }

        return d;
    }

    // Exchanges the two nibbles a swap row names.
    private static void Swap(byte[] d, (int Bit, int A, bool AHigh, int B, bool BHigh) s)
    {
        var a = s.AHigh ? d[s.A] >> 4 : d[s.A] & 0x0F;
        var b = s.BHigh ? d[s.B] >> 4 : d[s.B] & 0x0F;
        d[s.A] = s.AHigh ? (byte)((b << 4) | (d[s.A] & 0x0F)) : (byte)((d[s.A] & 0xF0) | b);
        d[s.B] = s.BHigh ? (byte)((a << 4) | (d[s.B] & 0x0F)) : (byte)((d[s.B] & 0xF0) | a);
    }

    private static byte[] BuildInverse()
    {
        var inverse = new byte[64];
        Array.Fill(inverse, (byte)0xFF);
        for (var i = 0; i < SwitchSheet.Length; i++)
        {
            inverse[SwitchSheet[i] >> 2] = (byte)i; // table values are multiples of 4, the low bits are kept separately
        }

        return inverse;
    }
}
