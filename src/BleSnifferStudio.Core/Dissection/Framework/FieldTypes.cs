// Basic data types of the field tree: byte ranges, node flags, typed field values and the nodes themselves.
//
// Everything in here is plain, immutable data without any reference to frames, the engine or the UI, so dissectors
// that are loaded at run time can be added later without changing these types.

using System.Globalization;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// A run of bytes inside one buffer of a dissected frame. Buffer 0 is the captured frame
/// (<c>Frame.Data</c>: access address first), buffers 1 and up are derived buffers such as a reassembled L2CAP SDU.
/// </summary>
/// <param name="Buffer">Buffer index.</param>
/// <param name="Offset">First byte.</param>
/// <param name="Length">Number of bytes.</param>
public readonly record struct ByteRange(int Buffer, int Offset, int Length)
{
    /// <summary>
    /// Offset behind the last byte.
    /// </summary>
    public int End => Offset + Length;

    /// <summary>
    /// True if <paramref name="inner"/> lies completely inside this range (same buffer).
    /// </summary>
    public bool Contains(ByteRange inner) => inner.Buffer == Buffer && inner.Offset >= Offset && inner.End <= End;

    /// <summary>
    /// True if the byte at <paramref name="index"/> of <paramref name="buffer"/> belongs to this range.
    /// </summary>
    public bool Contains(int buffer, int index) => buffer == Buffer && index >= Offset && index < End;
}

/// <summary>
/// Properties of a node that the UI shows as colours or icons and that filters can test.
/// </summary>
[Flags]
public enum NodeFlags
{
    /// <summary>
    /// Nothing special.
    /// </summary>
    None = 0,

    /// <summary>
    /// Informational remark (expert info).
    /// </summary>
    Info = 1,

    /// <summary>
    /// Something unusual but legal (retransmission, missed packets).
    /// </summary>
    Warning = 2,

    /// <summary>
    /// The bytes violate the format.
    /// </summary>
    Malformed = 4,

    /// <summary>
    /// The data ends before the format says it should.
    /// </summary>
    Truncated = 8,

    /// <summary>
    /// The content was guessed, not read from the capture.
    /// </summary>
    Inferred = 16,

    /// <summary>
    /// The bytes are encrypted and cannot be read.
    /// </summary>
    Encrypted = 32,

    /// <summary>
    /// The node shows derived data that has no bytes of its own at this place.
    /// </summary>
    Generated = 64,

    /// <summary>
    /// A dissector failed; the subtree was replaced.
    /// </summary>
    Error = 128,
}

/// <summary>
/// Kinds of <see cref="FieldValue"/>.
/// </summary>
public enum FieldType
{
    /// <summary>
    /// No value (a heading).
    /// </summary>
    None,

    /// <summary>
    /// Unsigned integer.
    /// </summary>
    UInt,

    /// <summary>
    /// Signed integer.
    /// </summary>
    Int,

    /// <summary>
    /// Boolean.
    /// </summary>
    Bool,

    /// <summary>
    /// Raw bytes.
    /// </summary>
    Bytes,

    /// <summary>
    /// Text.
    /// </summary>
    Text,

    /// <summary>
    /// Bluetooth device address (text form <c>AA:BB:CC:DD:EE:FF</c>).
    /// </summary>
    Address,

    /// <summary>
    /// UUID (short form text where possible).
    /// </summary>
    Uuid,
}

/// <summary>
/// Typed value of a field, so that filters compare numbers as numbers and bytes as bytes.
/// </summary>
public readonly struct FieldValue
{
    private FieldValue(FieldType type, ulong number, string? text, ReadOnlyMemory<byte> bytes)
    {
        Type = type;
        Number = number;
        Text = text;
        Bytes = bytes;
    }

    /// <summary>
    /// The kind of value.
    /// </summary>
    public FieldType Type { get; }

    /// <summary>
    /// Numeric content (<see cref="FieldType.UInt"/>, <see cref="FieldType.Int"/> as two's complement, <see cref="FieldType.Bool"/> 0/1).
    /// </summary>
    public ulong Number { get; }

    /// <summary>
    /// Text content (<see cref="FieldType.Text"/>, <see cref="FieldType.Address"/>, <see cref="FieldType.Uuid"/>).
    /// </summary>
    public string? Text { get; }

    /// <summary>
    /// Byte content (<see cref="FieldType.Bytes"/>).
    /// </summary>
    public ReadOnlyMemory<byte> Bytes { get; }

    /// <summary>
    /// True when there is no value.
    /// </summary>
    public bool IsNone => Type == FieldType.None;

    /// <summary>
    /// An unsigned integer.
    /// </summary>
    public static FieldValue OfUInt(ulong value) => new(FieldType.UInt, value, null, default);

    /// <summary>
    /// A signed integer.
    /// </summary>
    public static FieldValue OfInt(long value) => new(FieldType.Int, (ulong)value, null, default);

    /// <summary>
    /// A boolean.
    /// </summary>
    public static FieldValue OfBool(bool value) => new(FieldType.Bool, value ? 1UL : 0UL, null, default);

    /// <summary>
    /// A byte string (not copied).
    /// </summary>
    public static FieldValue OfBytes(ReadOnlyMemory<byte> value) => new(FieldType.Bytes, 0, null, value);

    /// <summary>
    /// A text.
    /// </summary>
    public static FieldValue OfText(string value) => new(FieldType.Text, 0, value, default);

    /// <summary>
    /// A device address in display form.
    /// </summary>
    public static FieldValue OfAddress(string value) => new(FieldType.Address, 0, value, default);

    /// <summary>
    /// A UUID in display form.
    /// </summary>
    public static FieldValue OfUuid(string value) => new(FieldType.Uuid, 0, value, default);

    /// <summary>
    /// Plain text form of the value (hex for bytes).
    /// </summary>
    public override string ToString() => Type switch
    {
        FieldType.UInt or FieldType.Bool => Number.ToString(CultureInfo.InvariantCulture),
        FieldType.Int => ((long)Number).ToString(CultureInfo.InvariantCulture),
        FieldType.Bytes => Convert.ToHexString(Bytes.Span),
        FieldType.Text or FieldType.Address or FieldType.Uuid => Text ?? "",
        _ => "",
    };
}

/// <summary>
/// One node of a field tree. Trees are immutable once built.
/// </summary>
public sealed class FieldNode
{
    /// <summary>
    /// Creates a node (use <see cref="FieldTreeBuilder"/> instead of calling this directly).
    /// </summary>
    public FieldNode(string label, string? abbrev, FieldValue value, string? display, ByteRange? range, int mask, NodeFlags flags,
        IReadOnlyList<FieldNode> children)
    {
        Label = label;
        Abbrev = abbrev;
        Value = value;
        Display = display;
        Range = range;
        Mask = mask;
        Flags = flags;
        Children = children;
    }

    /// <summary>
    /// Human readable name, e.g. <c>Opcode</c>.
    /// </summary>
    public string Label { get; }

    /// <summary>
    /// Filter name such as <c>att.opcode</c> (null for headings).
    /// </summary>
    public string? Abbrev { get; }

    /// <summary>
    /// Typed value.
    /// </summary>
    public FieldValue Value { get; }

    /// <summary>
    /// Text shown after the label (value with its name, units); null: show the plain value.
    /// </summary>
    public string? Display { get; }

    /// <summary>
    /// Bytes this node stands for; null for nodes without bytes.
    /// </summary>
    public ByteRange? Range { get; }

    /// <summary>
    /// Bit mask inside the first byte of <see cref="Range"/> for flag fields (0 = whole bytes).
    /// </summary>
    public int Mask { get; }

    /// <summary>
    /// Remarks and problems.
    /// </summary>
    public NodeFlags Flags { get; }

    /// <summary>
    /// Sub nodes.
    /// </summary>
    public IReadOnlyList<FieldNode> Children { get; }

    /// <summary>
    /// Label and value as one line, e.g. <c>Opcode: Write Request (0x12)</c>.
    /// </summary>
    public string Text => Display is not null ? $"{Label}: {Display}" : Value.IsNone ? Label : $"{Label}: {Value}";
}
