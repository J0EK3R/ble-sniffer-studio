// Dissector of the CaDA RaceCar advertising frames (revision 1, revision 2 and the answers of the car).
//
// Revision 1 hides an obfuscated 2.4 GHz remote-control frame in the advertising data (same obfuscation as the
// MouldKing family, with the remote address "CAR" and a 16 byte telegram whose 8 byte channel block is additionally
// encrypted with a cipher keyed by the random value it carries). Revision 2 sends the 16 byte telegram as it is.
// The car answers with a manufacturer data frame of its own. Frame shapes and byte meanings follow the public protocol
// documentation; bytes the documentation does not explain are shown raw.

using System.Globalization;
using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Heuristic dissector of CaDA RaceCar advertising data.
/// </summary>
public sealed class CaDADissector : IHeuristicDissector
{
    private const string Abbrev = "cada";
    private const byte Ctx2 = 0x26;

    // Remote address of revision 1 (three bytes).
    private static readonly byte[] Seed = [0x43, 0x41, 0x52];

    private static readonly byte[] Footer = [0xCC, 0xB8, 0x92];

    // The frame shapes in the order they are tried. Offsets are positions in the advertising data.
    private static readonly Shape[] Shapes =
    [
        new("manufacturer data (company 0xC200)", Kind.Rev1, 31, [new(3, [0x1B, 0xFF, 0x00, 0xC2]), new(7, [0xEE, 0x1B, 0xC8, 0xAF, 0x9F, 0x3C])], 7, 15),
        new("16-bit service UUID list", Kind.Rev1, 31, [new(3, [0x1B, 0x03]), new(5, [0xC0, 0x3D, 0xCA, 0x66, 0x6D, 0x32])], 5, 13),
        new("manufacturer data (company 0xC200)", Kind.Rev2, 23, [new(3, [0x13, 0xFF, 0x00, 0xC2]), new(8, [0x11, 0x11]), new(19, Footer)], 7, 0),
        new("16-bit service UUID list", Kind.Rev2, 31, [new(3, [0x1B, 0x03, 0xC0, 0x00]), new(8, [0x11, 0x11]), new(19, Footer)], 7, 0),
        new("manufacturer data (company 0xFFF0)", Kind.Rev1Car, 23, [new(3, [0x13, 0xFF, 0xF0, 0xFF, 0x75])], 7, 0),
        new("manufacturer data (company 0x11AA)", Kind.Rev2Car, 31, [new(0, [0x11, 0xFF, 0xAA, 0x11, 0x11])], 4, 0),
    ];

    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("vendor.cada", "CaDA RaceCar advertising");

    /// <inheritdoc />
    public Confidence Probe(in DissectInput input)
    {
        var shape = Find(input.Span);
        return shape is null ? Confidence.None : Check(shape, input.Span).Strong ? Confidence.Strong : Confidence.Weak;
    }

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var shape = Find(input.Span);
        if (shape is null)
        {
            tree.Note("CaDA RaceCar: the advertising data does not have a known frame shape", NodeFlags.Warning);
            return DissectResult.Done;
        }

        var check = Check(shape, input.Span);
        tree.AddProtocol(Abbrev);
        tree.Begin("CaDA RaceCar advertising", Abbrev, default, null, new ByteRange(input.Buffer, input.Offset, input.Length));
        Generated(tree, "Frame shape", ".shape", shape.Name);
        switch (shape.Kind)
        {
            case Kind.Rev1:
                Rev1(input, tree, shape, check);
                break;
            case Kind.Rev2:
                Rev2(input, tree, shape);
                break;
            default:
                Response(input, tree, shape);
                break;
        }

        if (!check.Strong)
        {
            tree.SetSummary($"{tree.Summary} ({check.Doubt})"); // text-only views must show the doubt as well
            tree.Note(check.Problem, NodeFlags.Warning);
        }

        tree.End();
        return DissectResult.Done;
    }

    /// <summary>
    /// Names of all fields this dissector can add (for the display filter).
    /// </summary>
    public static IEnumerable<string> FieldNames() =>
        new[]
        {
            "", ".shape", ".revision", ".payload", ".datagram", ".id", ".status", ".command", ".device", ".app", ".block", ".random", ".throttle",
            ".steering", ".lights", ".reserved", ".crc16", ".const", ".checksum", ".sequence", ".footer", ".end", ".session", ".model", ".flag", ".raw",
        }.Select(suffix => Abbrev + suffix);

    private static Shape? Find(ReadOnlySpan<byte> ad)
    {
        foreach (var shape in Shapes)
        {
            if (ad.Length == shape.AdLength && HasSegments(ad, shape.Segments))
            {
                return shape;
            }
        }

        return null;
    }

    private static bool HasSegments(ReadOnlySpan<byte> ad, Seg[] segments)
    {
        foreach (var segment in segments)
        {
            if (!ad.Slice(segment.Offset, segment.Bytes.Length).SequenceEqual(segment.Bytes))
            {
                return false;
            }
        }

        return true;
    }

    // What the content of the matched shape confirms: decoding for revision 1, checksum for revision 2, flag for the car.
    private static Verdict Check(Shape shape, ReadOnlySpan<byte> ad)
    {
        switch (shape.Kind)
        {
            case Kind.Rev1:
                var decoded = AdvPayloadCodec.Decode(ad[shape.PayloadOffset..], shape.HeaderOffset, 16, Ctx2, Seed)!;
                return new Verdict(decoded.SeedOk && decoded.CrcOk, decoded, decoded.SeedOk ? "CRC16 mismatch" : "seed bytes differ", "The decoded payload does not check out (" + (decoded.SeedOk ? "CRC16 mismatch" : "seed bytes differ") + "): damaged, or not this protocol");
            case Kind.Rev2:
                var telegram = ad.Slice(shape.PayloadOffset, 16);
                var ok = Rev2Checksum(telegram) == telegram[10] && telegram[15] == (telegram[0] & 0xF0);
                return new Verdict(ok, null, "checksum mismatch", "The checksum or the last footer byte of the telegram is wrong: damaged, or not this protocol");
            case Kind.Rev1Car:
                return new Verdict((ad[8] & 0x40) != 0, null, "status bit 6 not set", "Bit 6 of the status byte is not set, as the documentation requires for an answer of the car");
            default:
                return new Verdict(true, null, "", "");
        }
    }

    // Checksum: sum of the 16 clear bytes with the checksum byte set to zero.
    private static byte Rev2Checksum(ReadOnlySpan<byte> telegram)
    {
        var sum = 0;
        for (var i = 0; i < telegram.Length; i++)
        {
            sum += i switch { 7 or 8 => telegram[i] ^ telegram[10], 10 => 0, _ => telegram[i] };
        }

        return (byte)sum;
    }

    // Revision 1: the obfuscated payload, the decoded telegram (channel block decrypted) and the CRC16.
    private static void Rev1(DissectInput input, FieldTreeBuilder tree, Shape shape, Verdict check)
    {
        var decoded = check.Decoded!;
        var data = decoded.Data;
        var clear = data.AsSpan(8).ToArray(); // block as sent, replaced by the clear block below when it can be decrypted
        var status = data[1];
        var control = data[0] == 0x75 && status == 0x13;
        var block = control ? CaDACrypt.Decrypt(data.AsSpan(8)) : null;
        if (block is not null)
        {
            clear = block;
        }

        var telegram = data.AsSpan(0, 8).ToArray().Concat(clear).ToArray();
        var name = data[0] != 0x75 ? $"unknown datagram (first byte 0x{data[0]:X2})" : status switch
        {
            0x10 => "Scan (pairing request)",
            0x13 => "Control",
            _ => $"unknown status 0x{status:X2}",
        };
        var detail = block is null ? "" : " " + ControlText(clear[2], clear[3], clear[4], clear[0] | (clear[1] << 8));
        tree.SetSummary($"CaDA RaceCar - Rev1 {name}{detail}");
        Generated(tree, "Revision", ".revision", "1");
        var payloadStart = input.Offset + shape.PayloadOffset;
        var payloadLength = AdvPayloadCodec.PayloadLength(16, Seed.Length);
        tree.Add("Obfuscated payload", Abbrev + ".payload", FieldValue.OfBytes(input.Bytes.Slice(payloadStart, payloadLength)), $"{payloadLength} bytes",
            new ByteRange(input.Buffer, payloadStart, payloadLength));
        Generated(tree, "Datagram", ".datagram", name + detail);
        var buffer = tree.AddBuffer("Decoded telegram", telegram);
        ByteRange R(int offset, int length) => new(buffer, offset, length);
        tree.Begin("Decoded telegram", null, default, "16 bytes", R(0, 16));
        tree.Add("Id", Abbrev + ".id", FieldValue.OfUInt(data[0]), $"0x{data[0]:X2}", R(0, 1));
        tree.Add("Status", Abbrev + ".status", FieldValue.OfUInt(status), $"0x{status:X2} ({name})", R(1, 1));
        tree.Add("Device address", Abbrev + ".device", FieldValue.OfBytes(data.AsMemory(2, 3)), Hex(data.AsSpan(2, 3)), R(2, 3));
        tree.Add("App identifier", Abbrev + ".app", FieldValue.OfBytes(data.AsMemory(5, 3)), Hex(data.AsSpan(5, 3)), R(5, 3));
        if (block is not null)
        {
            ChannelBlock(tree, clear, R);
        }
        else
        {
            tree.Add("Block", Abbrev + ".block", FieldValue.OfBytes(data.AsMemory(8, 8)), Hex(data.AsSpan(8, 8)), R(8, 8));
            if (control)
            {
                tree.Note("The channel block could not be decrypted (a byte is not in the substitution table)", NodeFlags.Warning);
            }
        }

        tree.End();
        var crcRange = new ByteRange(input.Buffer, payloadStart + payloadLength - 2, 2);
        var crcText = $"0x{decoded.StoredCrc:X4}" + (decoded.CrcOk ? " (correct)" : $" (computed 0x{decoded.ComputedCrc:X4})");
        tree.Add("CRC16", Abbrev + ".crc16", FieldValue.OfUInt(decoded.StoredCrc), crcText, crcRange);
    }

    // The decrypted channel block of a control telegram.
    private static void ChannelBlock(FieldTreeBuilder tree, byte[] clear, Func<int, int, ByteRange> range)
    {
        tree.Begin("Channel block (decrypted)", Abbrev + ".block", FieldValue.OfBytes(clear), Hex(clear), range(8, 8), NodeFlags.Generated);
        var random = clear[0] | (clear[1] << 8);
        tree.Add("Random value (key)", Abbrev + ".random", FieldValue.OfUInt((ulong)random), $"0x{random:X4}", range(8, 2));
        tree.Add("Throttle", Abbrev + ".throttle", FieldValue.OfInt(128 - clear[2]), ThrottleText(clear[2]) + $" (byte 0x{clear[2]:X2})", range(10, 1));
        tree.Add("Steering", Abbrev + ".steering", FieldValue.OfInt(clear[3] - 128), SteeringText(clear[3]) + $" (byte 0x{clear[3]:X2})", range(11, 1));
        tree.Add("Lights", Abbrev + ".lights", FieldValue.OfUInt(clear[4]), LightsText(clear[4]), range(12, 1));
        tree.Add("Reserved", Abbrev + ".reserved", FieldValue.OfBytes(clear.AsMemory(5, 3)), Hex(clear.AsSpan(5, 3)), range(13, 3));
        tree.End();
    }

    // Revision 2: the telegram is plain, only throttle and steering are masked with the checksum.
    private static void Rev2(DissectInput input, FieldTreeBuilder tree, Shape shape)
    {
        var t = input.Span.Slice(shape.PayloadOffset, 16);
        var start = input.Offset + shape.PayloadOffset;
        ByteRange R(int offset, int length) => new(input.Buffer, start + offset, length);
        var name = t[0] switch { 0xAA => "Connect", 0xBB => "Control", _ => $"unknown command 0x{t[0]:X2}" };
        var throttle = (byte)(t[7] ^ t[10]);
        var steering = (byte)(t[8] ^ t[10]);
        var detail = t[0] == 0xBB ? " " + ControlText(throttle, steering, t[9], -1) + $" seq=0x{t[11]:X2}" : $" seq=0x{t[11]:X2}";
        tree.SetSummary($"CaDA RaceCar - Rev2 {name}{detail}");
        Generated(tree, "Revision", ".revision", "2");
        Generated(tree, "Datagram", ".datagram", name + detail);
        tree.Begin("Telegram", null, default, "16 bytes", R(0, 16));
        tree.Add("Command", Abbrev + ".command", FieldValue.OfUInt(t[0]), $"0x{t[0]:X2} ({name})", R(0, 1));
        tree.Add("Constant", Abbrev + ".const", FieldValue.OfBytes(input.Bytes.Slice(start + 1, 2)), Hex(t.Slice(1, 2)), R(1, 2));
        tree.Add("Device id", Abbrev + ".device", FieldValue.OfUInt((ulong)(t[3] | (t[4] << 8))), $"0x{t[4]:X2}{t[3]:X2}", R(3, 2));
        tree.Add("App id", Abbrev + ".app", FieldValue.OfUInt((ulong)(t[5] | (t[6] << 8))), $"0x{t[6]:X2}{t[5]:X2}", R(5, 2));
        tree.Add("Throttle", Abbrev + ".throttle", FieldValue.OfInt(128 - throttle), ThrottleText(throttle) + $" (byte 0x{t[7]:X2} xor checksum)", R(7, 1));
        tree.Add("Steering", Abbrev + ".steering", FieldValue.OfInt(steering - 128), SteeringText(steering) + $" (byte 0x{t[8]:X2} xor checksum)", R(8, 1));
        tree.Add("Lights", Abbrev + ".lights", FieldValue.OfUInt(t[9]), LightsText(t[9]), R(9, 1));
        var expected = Rev2Checksum(t);
        tree.Add("Checksum", Abbrev + ".checksum", FieldValue.OfUInt(t[10]), $"0x{t[10]:X2}" + (expected == t[10] ? " (correct)" : $" (computed 0x{expected:X2})"), R(10, 1));
        tree.Add("Sequence", Abbrev + ".sequence", FieldValue.OfUInt(t[11]), $"0x{t[11]:X2}", R(11, 1));
        tree.Add("Footer", Abbrev + ".footer", FieldValue.OfBytes(input.Bytes.Slice(start + 12, 3)), Hex(t.Slice(12, 3)), R(12, 3));
        tree.Add("End byte", Abbrev + ".end", FieldValue.OfUInt(t[15]), $"0x{t[15]:X2}" + (t[15] == (t[0] & 0xF0) ? " (high nibble of the command)" : ""), R(15, 1));
        tree.End();
        if (shape.AdLength == 31)
        {
            tree.Add("Session bytes", Abbrev + ".session", FieldValue.OfBytes(input.Bytes.Slice(start + 16, 8)), Hex(input.Span.Slice(shape.PayloadOffset + 16, 8)),
                new ByteRange(input.Buffer, start + 16, 8));
        }
    }

    // Answers of the car: a manufacturer data frame that is not obfuscated.
    private static void Response(DissectInput input, FieldTreeBuilder tree, Shape shape)
    {
        var length = shape.Kind == Kind.Rev1Car ? 16 : 14;
        var r = input.Span.Slice(shape.PayloadOffset, length);
        var start = input.Offset + shape.PayloadOffset;
        ByteRange R(int offset, int count) => new(input.Buffer, start + offset, count);
        var rev = shape.Kind == Kind.Rev1Car ? "1" : "2";
        tree.SetSummary($"CaDA RaceCar - Rev{rev} Response (car) " + (shape.Kind == Kind.Rev1Car
            ? $"status 0x{r[1]:X2} device {Hex(r.Slice(2, 3))} app {Hex(r.Slice(5, 3))}"
            : $"app 0x{r[2]:X2}{r[1]:X2} device 0x{r[4]:X2}{r[3]:X2} flag 0x{r[5]:X2} seq 0x{r[9]:X2}"));
        Generated(tree, "Revision", ".revision", rev);
        tree.Begin("Response", null, default, $"{length} bytes", R(0, length));
        if (shape.Kind == Kind.Rev1Car)
        {
            tree.Add("Id", Abbrev + ".id", FieldValue.OfUInt(r[0]), $"0x{r[0]:X2}", R(0, 1));
            tree.Add("Status", Abbrev + ".status", FieldValue.OfUInt(r[1]), $"0x{r[1]:X2}", R(1, 1));
            tree.Add("Device address", Abbrev + ".device", FieldValue.OfBytes(input.Bytes.Slice(start + 2, 3)), Hex(r.Slice(2, 3)), R(2, 3));
            tree.Add("App identifier", Abbrev + ".app", FieldValue.OfBytes(input.Bytes.Slice(start + 5, 3)), Hex(r.Slice(5, 3)), R(5, 3));
            tree.Add("Further bytes", Abbrev + ".raw", FieldValue.OfBytes(input.Bytes.Slice(start + 8, 8)), Hex(r.Slice(8, 8)), R(8, 8));
        }
        else
        {
            tree.Add("Model", Abbrev + ".model", FieldValue.OfUInt(r[0]), $"0x{r[0]:X2}", R(0, 1));
            tree.Add("App id", Abbrev + ".app", FieldValue.OfUInt((ulong)(r[1] | (r[2] << 8))), $"0x{r[2]:X2}{r[1]:X2}", R(1, 2));
            tree.Add("Device id", Abbrev + ".device", FieldValue.OfUInt((ulong)(r[3] | (r[4] << 8))), $"0x{r[4]:X2}{r[3]:X2}", R(3, 2));
            tree.Add("Flag", Abbrev + ".flag", FieldValue.OfUInt(r[5]), $"0x{r[5]:X2}", R(5, 1));
            tree.Add("Further bytes", Abbrev + ".raw", FieldValue.OfBytes(input.Bytes.Slice(start + 6, 3)), Hex(r.Slice(6, 3)), R(6, 3));
            tree.Add("Default sequence", Abbrev + ".sequence", FieldValue.OfUInt(r[9]), $"0x{r[9]:X2}", R(9, 1));
            tree.Add("Footer", Abbrev + ".footer", FieldValue.OfBytes(input.Bytes.Slice(start + 10, 4)), Hex(r.Slice(10, 4)), R(10, 4));
        }

        tree.End();
    }

    // "T=forward 50 S=left 10 L=front" style text.
    private static string ControlText(int throttleByte, int steeringByte, int lights, int random) =>
        $"T={ThrottleText(throttleByte)} S={SteeringText(steeringByte)} L={LightsText(lights)}" + (random >= 0 ? $" rnd=0x{random:X4}" : "");

    // The throttle byte is inverted: below 0x80 is forward.
    private static string ThrottleText(int value) => value == 0x80 ? "stop" : value < 0x80 ? $"forward {128 - value}" : $"reverse {value - 128}";

    private static string SteeringText(int value) => value == 0x80 ? "straight" : value < 0x80 ? $"left {128 - value}" : $"right {value - 128}";

    // Bit 0 front, bit 1 rear.
    private static string LightsText(int value)
    {
        var text = (value & 3) switch { 0 => "off", 1 => "front", 2 => "rear", _ => "front+rear" };
        return (value & ~3) == 0 ? text : text + string.Create(CultureInfo.InvariantCulture, $" (+0x{value & ~3:X2})");
    }

    private static string Hex(ReadOnlySpan<byte> bytes) => string.Join(' ', bytes.ToArray().Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    private static void Generated(FieldTreeBuilder tree, string label, string suffix, string value) =>
        tree.Add(label, Abbrev + suffix, FieldValue.OfText(value), value, null, 0, NodeFlags.Generated);

    private enum Kind { Rev1, Rev2, Rev1Car, Rev2Car }

    private sealed record Seg(int Offset, byte[] Bytes);

    private sealed record Shape(string Name, Kind Kind, int AdLength, Seg[] Segments, int PayloadOffset, int HeaderOffset);

    private sealed record Verdict(bool Strong, DecodedPayload? Decoded, string Doubt, string Problem);
}
