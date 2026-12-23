// Dissector of the values of service 0xAE3A (write 0xAE3B, notify 0xAE3C).
//
// Two kinds of devices use this service pair: hubs with an ASCII text protocol (`T`..`W` messages, assembled from the
// writes by MkhFramer at ingest time) and a module with a binary 18 byte frame that starts with CC AA BB. The
// characteristic UUID is the evidence that selects this dissector (the table key); the two payload forms are
// structurally incompatible in the documentation, so the form decides which of the two it is. The advertised device
// name is not consulted. A value of a characteristic whose handle is unknown never reaches this dissector.

using System.Globalization;
using System.Text;
using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Dissector registered for the characteristics 0xAE3B and 0xAE3C.
/// </summary>
public sealed class HubGattDissector : IDissector
{
    private const string Hub = "mkh";

    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("vendor.mkh", "Mould King hub / DIY module GATT values");

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var attr = input.Context.Link?.Att?.Attribute;
        var fromHub = attr?.Uuid == MkhFramer.NotifyCharacteristic;
        if (!fromHub && DiyFrame.HasMagic(input.Span))
        {
            DiyFrame.Write(input, tree);
        }
        else
        {
            WriteText(input, tree, fromHub, attr);
        }

        if (attr?.Quality == AttrQuality.Cached)
        {
            // the characteristic of the handle comes from an earlier connection: a changed GATT table would be misread, so say so
            tree.Note("the handle mapping was cached from an earlier connection to this device and was not discovered in this one", NodeFlags.Info);
            tree.SetSummary(tree.Summary + " (cached handle)");
        }

        return DissectResult.Done;
    }

    // The text protocol: what this value added to the stream of its characteristic.
    private static void WriteText(DissectInput input, FieldTreeBuilder tree, bool fromHub, AttributeRef? attr)
    {
        tree.AddProtocol(Hub);
        var side = fromHub ? "hub" : "controller";
        tree.Begin("Hub text protocol", Hub, default, null, new ByteRange(input.Buffer, input.Offset, input.Length));
        Evidence(tree, attr, fromHub);
        var stream = input.Context.Link?.Att?.Stream;
        if (stream is null)
        {
            tree.Note("this value was not assembled into messages (the packet is uncertain or the stream could not be followed)", NodeFlags.Warning);
            tree.SetSummary($"MKH {side} value (not assembled)");
            tree.End();
            return;
        }

        if (stream.Restarted)
        {
            tree.Note("a partial message was dropped: a gap or an uncertain packet came before this value", NodeFlags.Warning);
        }

        if (stream.Discarded > 0)
        {
            tree.Add("Bytes outside a message", Hub + ".discarded", FieldValue.OfUInt((ulong)stream.Discarded), $"{stream.Discarded} (skipped until the next 'T')", null, 0,
                NodeFlags.Generated);
        }

        var summaries = new List<string>();
        for (var i = 0; i < stream.Messages.Count; i++)
        {
            summaries.Add(Message(tree, stream.Messages[i], i + 1, fromHub));
        }

        if (stream.Buffered > 0)
        {
            tree.Add("Partial message", Hub + ".partial", FieldValue.OfUInt((ulong)stream.Buffered), $"{stream.Buffered} characters wait for more values", null, 0,
                NodeFlags.Generated);
            summaries.Add($"partial message ({stream.Buffered} characters so far)");
        }

        tree.SetSummary($"MKH {side} - " + (summaries.Count == 0 ? "no message in this value" : string.Join(" | ", summaries)));
        tree.End();
    }

    // How the characteristic was identified: by its UUID, learned from a discovery.
    private static void Evidence(FieldTreeBuilder tree, AttributeRef? attr, bool fromHub)
    {
        var uuid = fromHub ? "AE3C (notify)" : "AE3B (write)";
        var how = attr?.Quality == AttrQuality.Cached ? "known from an earlier connection to this device" : "learned from the discovery captured in this connection";
        tree.Add("Identified by", Hub + ".evidence", FieldValue.OfText(uuid), $"characteristic {uuid} of service AE3A, {how}", null, 0, NodeFlags.Generated);
    }

    // One assembled message with its decoded fields; returns its summary.
    private static string Message(FieldTreeBuilder tree, StreamMessage message, int number, bool fromHub)
    {
        var text = Encoding.ASCII.GetString(message.Bytes);
        var decoded = MkhCodec.Decode(text, fromHub);
        var buffer = tree.AddBuffer($"Message {number}", message.Bytes);
        var commandLength = fromHub ? 2 : 1;
        tree.Begin($"Message: {text}", Hub + ".message", FieldValue.OfText(text), null, new ByteRange(buffer, 0, message.Bytes.Length),
            message.Uncertain ? NodeFlags.Warning : NodeFlags.None);
        if (message.Parts > 1)
        {
            tree.Add("Assembled from", Hub + ".parts", FieldValue.OfUInt((ulong)message.Parts), $"{message.Parts} values", null, 0, NodeFlags.Generated);
        }

        foreach (var field in decoded.Fields)
        {
            ByteRange? range = field.Abbrev switch
            {
                "length" => new ByteRange(buffer, 1, 2),
                "cmd" => new ByteRange(buffer, 3, commandLength),
                "payload" when message.Bytes.Length > 4 + commandLength => new ByteRange(buffer, 3 + commandLength, message.Bytes.Length - 4 - commandLength),
                _ => null,
            };
            tree.Add(field.Label, Hub + "." + field.Abbrev, field.Value, field.Display, range, 0, range is null ? NodeFlags.Generated : NodeFlags.None);
        }

        tree.Add("Meaning", Hub + ".text", FieldValue.OfText(decoded.Summary), decoded.Summary, null, 0, NodeFlags.Generated);
        if (decoded.Problem is not null)
        {
            tree.Note($"message layout does not fit the documentation: {decoded.Problem}", NodeFlags.Warning);
        }

        if (decoded.Derived)
        {
            tree.Note("the documentation marks this command as derived: its layout was not verified on a real hub", NodeFlags.Info);
        }

        if (message.Uncertain)
        {
            tree.Note("assembled from doubtful values (gap or possible repetition): the content is uncertain", NodeFlags.Warning);
        }

        tree.End();
        return (message.Uncertain ? "(uncertain) " : "") + decoded.Summary + (decoded.Derived ? " (derived, not verified)" : "");
    }

    /// <summary>
    /// Names of all fields of this dissector (for the display filter).
    /// </summary>
    public static IEnumerable<string> FieldNames() =>
        new[] { "mkh", "mkh.evidence", "mkh.discarded", "mkh.partial", "mkh.message", "mkh.parts" }
            .Concat(MkhCodec.FieldNames().Select(n => "mkh." + n)).Concat(DiyFrame.FieldNames()).Distinct();
}

/// <summary>
/// The binary 18 byte frame of the DIY module: CC AA BB 01, four speed bytes, eight constant bytes, checksum, 33.
/// </summary>
internal static class DiyFrame
{
    private const int FrameLength = 18;

    // Constant bytes the documentation lists: they are checked and reported, never assumed.
    private static readonly byte[] Magic = [0xCC, 0xAA, 0xBB];

    public static bool HasMagic(ReadOnlySpan<byte> value) => value.Length >= 3 && value[..3].SequenceEqual(Magic);

    // Checksum rule of the documentation: sum of bytes 0..15 plus 0x34, low byte.
    public static byte Checksum(ReadOnlySpan<byte> frame)
    {
        var sum = 0x34;
        foreach (var b in frame[..16])
        {
            sum += b;
        }

        return (byte)sum;
    }

    public static void Write(DissectInput input, FieldTreeBuilder tree)
    {
        var value = input.Span;
        tree.AddProtocol("mkdiy");
        ByteRange R(int offset, int length) => new(input.Buffer, input.Offset + offset, length);
        tree.Begin("DIY module command frame", "diy", default, null, R(0, input.Length));
        tree.Add("Identified by", "diy.evidence", FieldValue.OfText("AE3B"),
            "characteristic AE3B of service AE3A with the binary frame header CC AA BB (the same characteristic carries the text protocol of the hubs)", null, 0,
            NodeFlags.Generated);
        if (value.Length != FrameLength)
        {
            tree.Note($"the frame has {value.Length} bytes, the documentation says {FrameLength}: shown as raw bytes", NodeFlags.Warning);
            tree.Add("Value", "diy.raw", FieldValue.OfBytes(value.ToArray()), Convert.ToHexString(value), R(0, value.Length));
            tree.SetSummary($"MK DIY - {value.Length} bytes, not an 18 byte frame");
            tree.End();
            return;
        }

        tree.Add("Header", "diy.header", FieldValue.OfBytes(value[..3].ToArray()), "CC AA BB", R(0, 3));
        tree.Add("Type", "diy.type", FieldValue.OfUInt(value[3]), $"0x{value[3]:X2}" + (value[3] == 1 ? "" : " (the documentation lists 0x01)"), R(3, 1));
        var parts = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var offset = value[4 + i] - 0x80;
            var letter = (char)('A' + i);
            var text = offset == 0 ? "stop" : $"{offset:+0;-0} from neutral 0x80";
            tree.Add($"Port {letter} speed", $"diy.speed.{char.ToLowerInvariant(letter)}", FieldValue.OfInt(offset), $"{text} (0x{value[4 + i]:X2})", R(4 + i, 1));
            if (offset != 0)
            {
                parts.Add($"{letter} {offset:+0;-0}");
            }
        }

        var reserved = value.Slice(8, 8);
        tree.Add("Reserved", "diy.reserved", FieldValue.OfBytes(reserved.ToArray()), Convert.ToHexString(reserved) + (reserved.ToArray().All(b => b == 0x80) ? "" : " (the documentation lists 0x80 x 8)"),
            R(8, 8));
        var expected = Checksum(value);
        var checksumOk = value[16] == expected;
        tree.Add("Checksum", "diy.checksum", FieldValue.OfUInt(value[16]), $"0x{value[16]:X2}" + (checksumOk ? " (correct)" : $" (computed 0x{expected:X2})"), R(16, 1));
        var footerOk = value[17] == 0x33;
        tree.Add("Footer", "diy.footer", FieldValue.OfUInt(value[17]), $"0x{value[17]:X2}" + (footerOk ? "" : " (the documentation lists 0x33)"), R(17, 1));
        if (!checksumOk || !footerOk)
        {
            tree.Note("checksum or footer does not match the documented rule: the frame may be damaged or of another kind", NodeFlags.Warning | NodeFlags.Inferred);
        }

        tree.Note("which speed direction is forward depends on the motor wiring and is not documented", NodeFlags.Info);
        tree.SetSummary("MK DIY - " + (parts.Count == 0 ? "all ports stop" : string.Join(", ", parts)));
        tree.End();
    }

    public static IEnumerable<string> FieldNames() =>
        new[] { "diy", "diy.evidence", "diy.raw", "diy.header", "diy.type", "diy.reserved", "diy.checksum", "diy.footer", "diy.speed.a", "diy.speed.b", "diy.speed.c", "diy.speed.d" };
}
