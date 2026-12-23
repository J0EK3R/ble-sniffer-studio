// Advertising data: the sequence of AD structures (length, type, value) inside advertising and scan response PDUs.

using System.Text;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Dissects AD structures.
/// </summary>
internal static class AdStructures
{
    /// <summary>
    /// Adds one node per AD structure; returns the device name if the data holds one.
    /// </summary>
    public static string? Dissect(ref Cursor c, FieldTreeBuilder tree)
    {
        string? name = null;
        string? shortName = null;
        while (c.Remaining > 0)
        {
            var start = c.Position;
            var length = c.Rest[0];
            if (length == 0)
            {
                // a zero length ends the significant part; the rest is padding
                tree.Begin("Padding", "ad.padding", default, null, c.RangeAt(start, c.Remaining));
                tree.End();
                c.Skip(c.Remaining);
                break;
            }

            var shown = Math.Min(1 + length, c.Remaining);
            var type = c.Remaining >= 2 ? c.Rest[1] : -1;
            var title = type < 0 ? "AD structure" : BleNames.AdType(type) ?? $"AD type 0x{type:X2}";
            tree.Begin($"{title}", "ad.structure", default, null, c.RangeAt(start, shown),
                1 + length > c.Remaining ? NodeFlags.Truncated | NodeFlags.Malformed : NodeFlags.None);
            c.U8("Length", "ad.length", out _, null, Fmt.Dec);
            if (type >= 0)
            {
                c.U8("Type", "ad.type", out _, t => BleNames.AdType(t));
                var valueLength = shown - 2;
                Value(ref c, tree, type, valueLength, ref name, ref shortName);
            }

            if (1 + length > shown)
            {
                tree.Truncated($"AD structure announces {length} bytes but only {shown - 1} are present", c.RangeAt(start, shown));
            }

            tree.End();
        }

        return name ?? shortName;
    }

    // The value part of one structure.
    private static void Value(ref Cursor c, FieldTreeBuilder tree, int type, int length, ref string? name, ref string? shortName)
    {
        switch (type)
        {
            case 0x01 when length >= 1:
                c.U8("Flags", "ad.flags", out var flags);
                FlagBits(ref c, flags);
                c.Skip(length - 1);
                break;
            case 0x08 or 0x09:
                c.Text(length, type == 0x09 ? "Device Name" : "Shortened Device Name", "ad.name", out var text);
                if (type == 0x09)
                {
                    name = text;
                }
                else
                {
                    shortName = text;
                }

                break;
            case 0x02 or 0x03 or 0x04 or 0x05 or 0x06 or 0x07:
                UuidList(ref c, tree, length, type <= 0x03 ? 2 : type <= 0x05 ? 4 : 16);
                break;
            case 0x0A when length == 1:
                c.I8("Power Level (dBm)", "ad.txpower", out _);
                break;
            case 0x16 or 0x20 or 0x21:
                ServiceData(ref c, tree, length, type == 0x16 ? 2 : type == 0x20 ? 4 : 16);
                break;
            case 0x19 when length == 2:
                c.U16("Appearance", "ad.appearance", out _);
                break;
            case 0xFF when length >= 2:
                c.U16("Company ID", "ad.company", out _, id => BleNames.Company(id));
                if (length > 2)
                {
                    c.Bytes(length - 2, "Manufacturer Data", "ad.mfr", out _);
                }

                break;
            default:
                if (length > 0)
                {
                    c.Bytes(length, "Data", "ad.data", out _);
                }

                break;
        }
    }

    private static void FlagBits(ref Cursor c, byte flags)
    {
        var at = c.Position - 1;
        c.Bits("LE Limited Discoverable Mode", "ad.flags.limited", at, 0x01, flags);
        c.Bits("LE General Discoverable Mode", "ad.flags.general", at, 0x02, flags);
        c.Bits("BR/EDR Not Supported", "ad.flags.nobredr", at, 0x04, flags);
        c.Bits("Simultaneous LE and BR/EDR (Controller)", "ad.flags.simctrl", at, 0x08, flags);
        c.Bits("Simultaneous LE and BR/EDR (Host)", "ad.flags.simhost", at, 0x10, flags);
    }

    private static void UuidList(ref Cursor c, FieldTreeBuilder tree, int length, int size)
    {
        var count = length / size;
        for (var i = 0; i < count; i++)
        {
            c.ReadUuid(size, "UUID", "ad.uuid", out _);
        }

        if (length % size != 0)
        {
            tree.Malformed($"UUID list of {length} bytes is not a multiple of {size}", c.RangeAt(c.Position, length % size));
            c.Skip(length % size);
        }
    }

    private static void ServiceData(ref Cursor c, FieldTreeBuilder tree, int length, int size)
    {
        if (length < size || !c.ReadUuid(size, "Service UUID", "ad.service", out _))
        {
            tree.Malformed("service data is shorter than its UUID", c.RangeAt(c.Position, Math.Min(length, c.Remaining)));
            c.Skip(length);
            return;
        }

        if (length > size)
        {
            c.Bytes(length - size, "Service Data", "ad.servicedata", out _);
        }
    }

    /// <summary>
    /// Text of printable bytes (for the summary), or null if the bytes are not printable.
    /// </summary>
    public static string? Printable(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 0 && bytes.ToArray().All(b => b is >= 32 and < 127) ? Encoding.ASCII.GetString(bytes) : null;
}
