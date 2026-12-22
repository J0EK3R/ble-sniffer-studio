// Bluetooth UUID value type: 128 bit, remembers whether it is a shortened form of the Bluetooth base UUID.

using System.Globalization;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// A UUID. 16 and 32 bit UUIDs are stored in their 128 bit form (Bluetooth base UUID
/// <c>00000000-0000-1000-8000-00805F9B34FB</c>) and displayed in the short form again.
/// </summary>
public readonly record struct Uuid
{
    // low 96 bits of the base UUID (the 32 bit alias goes into the top 32 bits)
    private const ulong BaseLow = 0x800000805F9B34FBUL;
    private const ulong BaseHighLow = 0x0000000000001000UL;

    private readonly ulong _high;
    private readonly ulong _low;

    private Uuid(ulong high, ulong low)
    {
        _high = high;
        _low = low;
    }

    /// <summary>
    /// True if this is a shortened Bluetooth UUID (16 or 32 bit).
    /// </summary>
    public bool IsShort => _low == BaseLow && (_high & 0xFFFFFFFFUL) == BaseHighLow;

    /// <summary>
    /// The 16 bit alias, or null if the UUID is not a 16 bit alias.
    /// </summary>
    public ushort? Short16 => IsShort && (_high >> 48) == 0 ? (ushort)(_high >> 32) : null;

    /// <summary>
    /// A 16 bit UUID.
    /// </summary>
    public static Uuid FromShort(ushort value) => new(((ulong)value << 32) | BaseHighLow, BaseLow);

    /// <summary>
    /// Reads a UUID of 2, 4 or 16 bytes in on-air (little endian) order.
    /// </summary>
    public static bool TryRead(ReadOnlySpan<byte> littleEndian, out Uuid uuid)
    {
        uuid = default;
        switch (littleEndian.Length)
        {
            case 2:
                uuid = FromShort((ushort)(littleEndian[0] | (littleEndian[1] << 8)));
                return true;
            case 4:
                uuid = new Uuid(((ulong)((uint)littleEndian[0] | ((uint)littleEndian[1] << 8) | ((uint)littleEndian[2] << 16) | ((uint)littleEndian[3] << 24)) << 32) | BaseHighLow, BaseLow);
                return true;
            case 16:
                ulong high = 0, low = 0;
                for (var i = 0; i < 8; i++)
                {
                    low |= (ulong)littleEndian[i] << (8 * i);
                    high |= (ulong)littleEndian[8 + i] << (8 * i);
                }

                uuid = new Uuid(high, low);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Parses text such as <c>AE3B</c>, <c>0xAE3B</c> or the 36 character form (case insensitive).
    /// </summary>
    public static bool TryParse(string text, out Uuid uuid)
    {
        uuid = default;
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (text.Length == 4 && ushort.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var s))
        {
            uuid = FromShort(s);
            return true;
        }

        var hex = text.Replace("-", "");
        if (hex.Length != 32 || !hex.All(Uri.IsHexDigit))
        {
            return false;
        }

        var big = Convert.FromHexString(hex);
        return TryRead(big.Reverse().ToArray(), out uuid);
    }

    /// <summary>
    /// Short form (<c>AE3B</c>, or 8 digits for a 32 bit alias) or the dashed 128 bit form, upper case.
    /// </summary>
    public override string ToString()
    {
        if (Short16 is { } s)
        {
            return s.ToString("X4", CultureInfo.InvariantCulture);
        }

        if (IsShort)
        {
            return ((uint)(_high >> 32)).ToString("X8", CultureInfo.InvariantCulture);
        }

        var hex = _high.ToString("X16", CultureInfo.InvariantCulture) + _low.ToString("X16", CultureInfo.InvariantCulture);
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }
}
