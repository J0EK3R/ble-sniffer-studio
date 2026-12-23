// Bounds checked reading of bytes combined with adding the matching tree nodes.
//
// A Cursor walks over one slice of a buffer. Every Read* method returns false instead of throwing when the bytes are
// missing, and (when the field is shown) adds a node whose range covers exactly the bytes read. Dissectors check the
// results and stop at the first problem, which they report with FieldTreeBuilder.Truncated / Malformed.

using System.Text;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// How a numeric field is displayed.
/// </summary>
public enum Fmt
{
    /// <summary>
    /// Hexadecimal with 0x prefix, as many digits as the field has bytes.
    /// </summary>
    Hex,

    /// <summary>
    /// Decimal.
    /// </summary>
    Dec,
}

/// <summary>
/// Reads fields from a slice of a buffer and adds them to a tree.
/// </summary>
public ref struct Cursor
{
    private readonly ReadOnlySpan<byte> _data;
    private readonly int _buffer;
    private readonly int _base;
    private int _pos;

    /// <summary>
    /// Creates a cursor over <paramref name="data"/>, which starts at <paramref name="baseOffset"/> of buffer <paramref name="buffer"/>.
    /// </summary>
    public Cursor(ReadOnlySpan<byte> data, int buffer, int baseOffset, FieldTreeBuilder tree)
    {
        _data = data;
        _buffer = buffer;
        _base = baseOffset;
        Tree = tree;
        _pos = 0;
    }

    /// <summary>
    /// The tree the fields go to.
    /// </summary>
    public FieldTreeBuilder Tree { get; }

    /// <summary>
    /// Bytes not read yet.
    /// </summary>
    public readonly int Remaining => _data.Length - _pos;

    /// <summary>
    /// Offset of the next byte inside the slice.
    /// </summary>
    public readonly int Position => _pos;

    /// <summary>
    /// The unread bytes.
    /// </summary>
    public readonly ReadOnlySpan<byte> Rest => _data[_pos..];

    /// <summary>
    /// Range of <paramref name="length"/> bytes starting <paramref name="start"/> bytes into the slice.
    /// </summary>
    public readonly ByteRange RangeAt(int start, int length) => new(_buffer, _base + start, length);

    /// <summary>
    /// Range of the unread bytes.
    /// </summary>
    public readonly ByteRange RestRange => new(_buffer, _base + _pos, Remaining);

    /// <summary>
    /// Range from <paramref name="start"/> (a <see cref="Position"/> value) to the current position.
    /// </summary>
    public readonly ByteRange Since(int start) => new(_buffer, _base + start, _pos - start);

    /// <summary>
    /// Skips <paramref name="count"/> bytes (fewer if the slice ends).
    /// </summary>
    public void Skip(int count) => _pos += Math.Min(Math.Max(count, 0), Remaining);

    /// <summary>
    /// Reads one byte and shows it.
    /// </summary>
    public bool U8(string label, string abbrev, out byte value, Func<int, string?>? names = null, Fmt fmt = Fmt.Hex, bool show = true)
    {
        var ok = Read(1, out var raw);
        value = (byte)raw;
        if (ok && show)
        {
            AddNumber(label, abbrev, raw, 1, names, fmt, 1);
        }

        return ok;
    }

    /// <summary>
    /// Reads a signed byte and shows it in decimal.
    /// </summary>
    public bool I8(string label, string abbrev, out sbyte value)
    {
        var ok = Read(1, out var raw);
        value = (sbyte)raw;
        if (ok)
        {
            Tree.Add(label, abbrev, FieldValue.OfInt(value), value.ToString(System.Globalization.CultureInfo.InvariantCulture), RangeAt(_pos - 1, 1));
        }

        return ok;
    }

    /// <summary>
    /// Reads a little endian 16 bit value and shows it.
    /// </summary>
    public bool U16(string label, string abbrev, out ushort value, Func<int, string?>? names = null, Fmt fmt = Fmt.Hex, string? unit = null,
        double scale = 1)
    {
        var ok = Read(2, out var raw);
        value = (ushort)raw;
        if (ok)
        {
            AddNumber(label, abbrev, raw, 2, names, fmt, 2, unit, scale);
        }

        return ok;
    }

    /// <summary>
    /// Reads a little endian 24 bit value and shows it.
    /// </summary>
    public bool U24(string label, string abbrev, out uint value, Fmt fmt = Fmt.Hex)
    {
        var ok = Read(3, out var raw);
        value = (uint)raw;
        if (ok)
        {
            AddNumber(label, abbrev, raw, 3, null, fmt, 3);
        }

        return ok;
    }

    /// <summary>
    /// Reads a little endian 32 bit value and shows it.
    /// </summary>
    public bool U32(string label, string abbrev, out uint value, Fmt fmt = Fmt.Hex)
    {
        var ok = Read(4, out var raw);
        value = (uint)raw;
        if (ok)
        {
            AddNumber(label, abbrev, raw, 4, null, fmt, 4);
        }

        return ok;
    }

    /// <summary>
    /// Reads bytes and shows them as a hex string.
    /// </summary>
    public bool Bytes(int count, string label, string abbrev, out ReadOnlyMemory<byte> value, bool reverse = false)
    {
        value = default;
        if (count < 0 || Remaining < count)
        {
            return false;
        }

        var start = _pos;
        value = _data.Slice(_pos, count).ToArray();
        _pos += count;
        var text = reverse ? Convert.ToHexString(value.Span.ToArray().Reverse().ToArray()) : Convert.ToHexString(value.Span);
        Tree.Add(label, abbrev, FieldValue.OfBytes(value), text.Length > 96 ? text[..96] + "..." : text, Since(start));
        return true;
    }

    /// <summary>
    /// Reads a 6 byte device address (on-air order, shown most significant byte first).
    /// </summary>
    public bool Address(string label, string abbrev, out string address, string? kind = null)
    {
        address = "";
        if (Remaining < 6)
        {
            return false;
        }

        var start = _pos;
        address = Protocol.BleAdvParser.FormatAddress(_data.Slice(_pos, 6));
        _pos += 6;
        Tree.Add(label, abbrev, FieldValue.OfAddress(address), kind is null ? address : $"{address} ({kind})", Since(start));
        return true;
    }

    /// <summary>
    /// Reads a UUID of 2, 4 or 16 bytes and shows it with its well known name.
    /// </summary>
    public bool ReadUuid(int length, string label, string abbrev, out Uuid uuid)
    {
        uuid = default;
        if (length is not (2 or 4 or 16) || Remaining < length || !Uuid.TryRead(_data.Slice(_pos, length), out uuid))
        {
            return false;
        }

        var start = _pos;
        _pos += length;
        var name = BleNames.Uuid(uuid);
        Tree.Add(label, abbrev, FieldValue.OfUuid(uuid.ToString()), name is null ? uuid.ToString() : $"{name} ({uuid})", Since(start));
        return true;
    }

    /// <summary>
    /// Reads <paramref name="count"/> bytes as UTF-8 text.
    /// </summary>
    public bool Text(int count, string label, string abbrev, out string text)
    {
        text = "";
        if (count < 0 || Remaining < count)
        {
            return false;
        }

        var start = _pos;
        text = Encoding.UTF8.GetString(_data.Slice(_pos, count)).Replace('\0', ' ');
        _pos += count;
        Tree.Add(label, abbrev, FieldValue.OfText(text), $"\"{text}\"", Since(start));
        return true;
    }

    /// <summary>
    /// Takes <paramref name="count"/> bytes without adding a node; false if they are not there.
    /// </summary>
    public bool Take(int count, out ReadOnlySpan<byte> bytes)
    {
        bytes = default;
        if (count < 0 || Remaining < count)
        {
            return false;
        }

        bytes = _data.Slice(_pos, count);
        _pos += count;
        return true;
    }

    /// <summary>
    /// Reads a little endian value of up to 8 bytes without showing it.
    /// </summary>
    public bool Read(int count, out ulong value)
    {
        value = 0;
        if (count > 8 || Remaining < count)
        {
            return false;
        }

        for (var i = count - 1; i >= 0; i--)
        {
            value = (value << 8) | _data[_pos + i];
        }

        _pos += count;
        return true;
    }

    /// <summary>
    /// Shows a flag bit (or bit group) of a value that was read earlier.
    /// </summary>
    public readonly void Bits(string label, string abbrev, int byteIndex, int mask, int value, string? display = null)
    {
        var shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        var v = (value & mask) >> shift;
        Tree.Add(label, abbrev, FieldValue.OfUInt((ulong)v), display ?? v.ToString(System.Globalization.CultureInfo.InvariantCulture),
            RangeAt(byteIndex, 1), mask);
    }

    /// <summary>
    /// Shows the unread bytes as "Undissected data" (if any) and consumes them.
    /// </summary>
    public void Leftover(string label = "Undissected data")
    {
        if (Remaining > 0)
        {
            Bytes(Remaining, label, "data.undissected", out _);
        }
    }

    /// <summary>
    /// Reports that <paramref name="needed"/> more bytes were expected and shows what is left. Returns false.
    /// </summary>
    public bool Short(string what, int needed)
    {
        Tree.Truncated($"{what}: {needed} byte(s) expected, {Remaining} present", RestRange);
        _pos = _data.Length;
        return false;
    }

    private readonly void AddNumber(string label, string abbrev, ulong raw, int width, Func<int, string?>? names, Fmt fmt, int bytes,
        string? unit = null, double scale = 1)
    {
        var shown = fmt == Fmt.Hex ? "0x" + raw.ToString("X" + width * 2, System.Globalization.CultureInfo.InvariantCulture)
            : raw.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string display;
        if (names?.Invoke((int)raw) is { } name)
        {
            display = $"{name} ({shown})";
        }
        else if (unit is not null)
        {
            display = $"{(raw * scale).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} {unit} ({shown})";
        }
        else
        {
            display = shown;
        }

        Tree.Add(label, abbrev, FieldValue.OfUInt(raw), display, RangeAt(_pos - bytes, bytes));
    }
}
