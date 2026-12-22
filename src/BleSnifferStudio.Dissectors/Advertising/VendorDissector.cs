// Shared part of the advertising vendor dissectors: recognition by frame shape and decoding, and the field tree.
//
// A concrete protocol only supplies its frame shapes and the table that names a decoded datagram. The tree shows the
// obfuscated payload as it is on air (with its byte range inside the packet), the decoded datagram in a derived
// buffer, and the values that can be read from the datagram. The advertising payload is a public obfuscation of a
// remote-control telegram; no Bluetooth link encryption is involved.

using System.Globalization;
using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// How the data bytes of a command datagram are split into channel values.
/// </summary>
public enum ChannelLayout
{
    /// <summary>
    /// The data bytes are not interpreted.
    /// </summary>
    None,

    /// <summary>
    /// Four channels A to D in two bytes, high nibble first.
    /// </summary>
    Nibbles4,

    /// <summary>
    /// Eight channels A to H in four bytes, high nibble first.
    /// </summary>
    Nibbles8,

    /// <summary>
    /// Six channels A to F, one byte each (0x80 is neutral).
    /// </summary>
    Bytes6,
}

/// <summary>
/// What a decoded datagram is, according to the command table of its protocol.
/// </summary>
/// <param name="Manufacturer">Manufacturer shown in the summary.</param>
/// <param name="Name">Datagram name (device family and kind).</param>
/// <param name="IsCommand">True for control commands (the data bytes are shown), false for connect and unknown datagrams.</param>
/// <param name="Layout">Channel layout of the data bytes.</param>
public sealed record DatagramKind(string Manufacturer, string Name, bool IsCommand, ChannelLayout Layout = ChannelLayout.None);

/// <summary>
/// Base class of the vendor dissectors that live in advertising data.
/// </summary>
public abstract class VendorDissector : IHeuristicDissector
{
    /// <summary>
    /// Creates the dissector.
    /// </summary>
    /// <param name="info">Identity of the dissector.</param>
    /// <param name="abbrev">Field prefix and protocol abbreviation.</param>
    /// <param name="title">Name of the protocol node.</param>
    protected VendorDissector(DissectorInfo info, string abbrev, string title)
    {
        Info = info;
        Abbrev = abbrev;
        Title = title;
    }

    /// <inheritdoc />
    public DissectorInfo Info { get; }

    /// <summary>
    /// Field prefix and protocol abbreviation.
    /// </summary>
    protected string Abbrev { get; }

    private string Title { get; }

    /// <summary>
    /// The frame shapes the protocol uses.
    /// </summary>
    protected abstract IReadOnlyList<VendorVariant> Variants { get; }

    /// <summary>
    /// Names the datagram: what the command byte means for this protocol and shape.
    /// </summary>
    protected abstract DatagramKind Classify(VendorVariant variant, byte[] datagram);

    /// <summary>
    /// Text that follows the datagram name in the summary (command, device id and, for commands, the data bytes).
    /// </summary>
    protected abstract string Detail(DatagramKind kind, byte[] datagram);

    /// <inheritdoc />
    public Confidence Probe(in DissectInput input) => VendorMatcher.Find(input.Span, Variants)?.Confidence ?? Confidence.None;

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var match = VendorMatcher.Find(input.Span, Variants);
        if (match is null)
        {
            tree.Note($"{Title}: the advertising data does not have a known frame shape", NodeFlags.Warning);
            return DissectResult.Done;
        }

        Write(input, match, tree);
        return DissectResult.Done;
    }

    // Writes the protocol node: shape, manufacturer, payload, datagram name, decoded datagram, checks.
    private void Write(DissectInput input, VendorMatch match, FieldTreeBuilder tree)
    {
        var (variant, decoded) = (match.Variant, match.Decoded);
        var kind = Classify(variant, decoded.Data);
        var detail = Detail(kind, decoded.Data);
        tree.AddProtocol(Abbrev);
        // A weak match (right shape, damaged or foreign payload) says so in the summary: the packet list shows no flags.
        var doubt = decoded.CrcOk && decoded.SeedOk ? "" : decoded.SeedOk ? " (CRC16 mismatch)" : " (seed bytes differ)";
        tree.SetSummary($"{kind.Manufacturer} - {kind.Name}{detail}{doubt}");
        tree.Begin(Title, Abbrev, default, null, new ByteRange(input.Buffer, input.Offset, input.Length));
        GeneratedText(tree, "Frame shape", ".platform", variant.Shape);
        GeneratedText(tree, "Manufacturer", ".manufacturer", kind.Manufacturer);
        var payloadStart = input.Offset + variant.PayloadOffset;
        var payloadLength = AdvPayloadCodec.PayloadLength(decoded.Data.Length);
        tree.Add("Obfuscated payload", Abbrev + ".payload", FieldValue.OfBytes(input.Bytes.Slice(payloadStart, payloadLength)), $"{payloadLength} bytes",
            new ByteRange(input.Buffer, payloadStart, payloadLength));
        GeneratedText(tree, "Datagram", ".datagram", kind.Name + detail);
        Datagram(tree, kind, decoded.Data);
        var crcRange = new ByteRange(input.Buffer, payloadStart + payloadLength - 2, 2);
        var crcText = $"0x{decoded.StoredCrc:X4}" + (decoded.CrcOk ? " (correct)" : $" (computed 0x{decoded.ComputedCrc:X4})");
        tree.Add("CRC16", Abbrev + ".crc16", FieldValue.OfUInt(decoded.StoredCrc), crcText, crcRange);
        if (!decoded.CrcOk || !decoded.SeedOk)
        {
            tree.Note("The decoded payload does not check out (" + (decoded.SeedOk ? "CRC16 mismatch" : "seed bytes differ") + "): damaged, or not this protocol",
                NodeFlags.Warning);
        }

        tree.End();
    }

    private void GeneratedText(FieldTreeBuilder tree, string label, string abbrev, string value) =>
        tree.Add(label, Abbrev + abbrev, FieldValue.OfText(value), value, null, 0, NodeFlags.Generated);

    // The decoded datagram lives in a derived buffer so the hex view can show it next to the packet bytes.
    private void Datagram(FieldTreeBuilder tree, DatagramKind kind, byte[] data)
    {
        var buffer = tree.AddBuffer("Decoded datagram", data);
        ByteRange R(int offset, int length) => new(buffer, offset, length);
        var last = data.Length - 1;
        tree.Begin("Decoded datagram", null, default, $"{data.Length} bytes", R(0, data.Length));
        tree.Add("Command", Abbrev + ".cmd", FieldValue.OfUInt(data[0]), $"0x{data[0]:X2}", R(0, 1));
        var id = (data[1] << 8) | data[2];
        tree.Add("Device ID", Abbrev + ".id", FieldValue.OfUInt((ulong)id), $"0x{id:X4}", R(1, 2));
        tree.Add("Data", Abbrev + ".data", FieldValue.OfBytes(data.AsMemory(3, last - 3)), Hexes(data.AsSpan(3, last - 3)), R(3, last - 3));
        Channels(tree, kind.Layout, data, R);
        tree.Add("End byte", Abbrev + ".trailer", FieldValue.OfUInt(data[last]), $"0x{data[last]:X2}" + TrailerRelation(data[0], data[last]), R(last, 1));
        tree.End();
    }

    // The end byte is derived from the command byte; the rule differs between devices, so only the relation is named.
    private static string TrailerRelation(byte command, byte end) =>
        (byte)(command ^ end) == 0xFF ? " (complement of the command)" : (byte)(command + end) == 0 ? " (0x100 minus the command)" : "";

    // Channel values of a command datagram, one node per port.
    private void Channels(FieldTreeBuilder tree, ChannelLayout layout, byte[] data, Func<int, int, ByteRange> range)
    {
        var count = layout switch { ChannelLayout.Nibbles4 => 4, ChannelLayout.Nibbles8 => 8, ChannelLayout.Bytes6 => 6, _ => 0 };
        if (count == 0 || data.Length < 4)
        {
            return;
        }

        tree.Begin("Channels", null, default, null, range(3, layout == ChannelLayout.Bytes6 ? 6 : count / 2));
        for (var i = 0; i < count; i++)
        {
            var port = (char)('A' + i);
            var nibbles = layout != ChannelLayout.Bytes6;
            var index = 3 + (nibbles ? i / 2 : i);
            var raw = nibbles ? (i % 2 == 0 ? data[index] >> 4 : data[index] & 0x0F) : data[index];
            var text = nibbles ? NibbleText(raw) : ByteText(raw);
            var mask = nibbles ? (i % 2 == 0 ? 0xF0 : 0x0F) : 0;
            tree.Add($"Port {port}", $"{Abbrev}.port.{char.ToLowerInvariant(port)}", FieldValue.OfUInt((ulong)raw), text, range(index, 1), mask);
        }

        tree.End();
    }

    // Nibble channel value: 0 stop, 1..7 reverse (7 = full), 9..F forward (F = full); 8 is not a drive value here.
    private static string NibbleText(int nibble) => nibble switch
    {
        0 => "stop",
        < 8 => $"reverse {nibble}/7",
        8 => "not a drive value (neutral of other devices)",
        _ => $"forward {nibble - 8}/7",
    };

    // Byte channel value: 0x80 stop, below reverse (0x00 = full), above forward (0xFF = full).
    private static string ByteText(int value) => value switch
    {
        0x80 => "stop",
        < 0x80 => string.Create(CultureInfo.InvariantCulture, $"reverse {(0x80 - value) * 100 / 128}%"),
        _ => string.Create(CultureInfo.InvariantCulture, $"forward {(value - 0x80) * 100 / 127}%"),
    };

    /// <summary>
    /// Hex bytes separated by spaces, lower case.
    /// </summary>
    protected static string Hexes(ReadOnlySpan<byte> bytes)
    {
        var parts = new string[bytes.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = bytes[i].ToString("x2", CultureInfo.InvariantCulture);
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// <c>Cmd[xx] ID[xx xx]</c> followed by the data bytes 3 up to the one before the end byte when <paramref name="withData"/> is set.
    /// </summary>
    protected static string Describe(byte[] datagram, bool withData)
    {
        var text = $"Cmd[{datagram[0]:x2}] ID[{Hexes(datagram.AsSpan(1, 2))}]";
        return withData ? $"{text} {Hexes(datagram.AsSpan(3, datagram.Length - 4))}" : text;
    }

    /// <summary>
    /// Names of all fields this dissector can add (for the display filter).
    /// </summary>
    public IEnumerable<string> FieldNames()
    {
        string[] suffixes = [".platform", ".manufacturer", ".payload", ".datagram", ".cmd", ".id", ".data", ".crc16", ".trailer"];
        yield return Abbrev;
        foreach (var suffix in suffixes)
        {
            yield return Abbrev + suffix;
        }

        for (var port = 'a'; port <= 'h'; port++)
        {
            yield return $"{Abbrev}.port.{port}";
        }
    }
}
