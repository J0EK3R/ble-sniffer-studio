// Tests of the CaDA RaceCar decoder against the vectors of the public protocol documentation (tests/vectors/dissect/cada-documented.json):
// the cipher pairs, the encoded revision 1 frames, the revision 2 telegrams, plus negative and robustness tests.

using System.Text.Json.Nodes;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Dissectors;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Dissectors.Tests;

/// <summary>
/// CaDA RaceCar cipher and frame decoding.
/// </summary>
public class CaDATests
{
    private const string AdvA = "BBAA99887766";

    private static JsonArray Rows(string name) => Vectors.Load("dissect/cada-documented.json")[name]!.AsArray();

    private static byte[] Bytes(string hex) => Vectors.Hex(hex.Replace(" ", ""));

    public static IEnumerable<object[]> Indexes(string name) => Rows(name).Select((_, i) => new object[] { i });

    public static IEnumerable<object[]> CryptRows() => Indexes("crypt");

    public static IEnumerable<object[]> Rev1Rows() => Indexes("rev1");

    public static IEnumerable<object[]> Rev2Rows() => Indexes("rev2");

    private static DissectedFrame Dissect(byte[] ad)
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        return rig.Service.Dissect(rig.Feed("B 1000 37 -50 1 01 0 " + Lines.AdvHex(0, [.. Convert.FromHexString(AdvA), .. ad]))!);
    }

    private static FieldNode? Find(IEnumerable<FieldNode> nodes, string abbrev)
    {
        foreach (var node in nodes)
        {
            if (node.Abbrev == abbrev)
            {
                return node;
            }

            if (Find(node.Children, abbrev) is { } inner)
            {
                return inner;
            }
        }

        return null;
    }

    private static long Value(DissectedFrame d, string abbrev) => (long)Find(d.Roots, abbrev)!.Value.Number;

    // Advertising data of an encoded revision 1 vector.
    private static byte[] Rev1Ad(JsonNode row)
    {
        var unpadded = row["shape"]!.GetValue<string>() == "without padding";
        byte[] head = unpadded ? [0x02, 0x01, 0x06, 0x1B, 0xFF, 0x00, 0xC2] : [0x02, 0x01, 0x1A, 0x1B, 0x03];
        return [.. head, .. Bytes(row["encoded"]!.GetValue<string>()), .. Bytes(row["padding"]!.GetValue<string>())];
    }

    // Advertising data of a revision 2 telegram (shape without padding).
    private static byte[] Rev2Ad(byte[] telegram) => [0x02, 0x01, 0x06, 0x13, 0xFF, 0x00, 0xC2, .. telegram];

    [Theory]
    [MemberData(nameof(CryptRows))]
    public void CipherPairsOfTheDocumentationAreDecrypted(int index)
    {
        var row = Rows("crypt")[index]!;
        Assert.Equal(Bytes(row["clear"]!.GetValue<string>()), CaDACrypt.Decrypt(Bytes(row["encrypted"]!.GetValue<string>())));
    }

    [Fact]
    public void CipherRejectsWrongLength()
    {
        Assert.Null(CaDACrypt.Decrypt(new byte[7]));
        Assert.Null(CaDACrypt.Decrypt(new byte[9]));
    }

    [Theory]
    [MemberData(nameof(Rev1Rows))]
    public void Rev1FramesDecodeToTheirTelegram(int index)
    {
        var row = Rows("rev1")[index]!;
        var result = Dissect(Rev1Ad(row));
        Assert.Equal("cada", result.Protocol);
        Assert.Equal(0, (int)(result.Flags & (NodeFlags.Inferred | NodeFlags.Warning)));
        Assert.Equal(Convert.ToUInt64(row["crc16"]!.GetValue<string>(), 16), Find(result.Roots, "cada.crc16")!.Value.Number);
        var raw = Bytes(row["raw"]!.GetValue<string>());
        var decoded = result.Buffer(1).ToArray();
        Assert.Equal(raw[..8], decoded[..8]); // id, status, device address and app identifier are not encrypted
        if (row["throttle"] is { } throttle)
        {
            Assert.Equal(throttle.GetValue<long>(), Value(result, "cada.throttle"));
            Assert.Equal(row["steering"]!.GetValue<long>(), Value(result, "cada.steering"));
            Assert.Equal(row["lights"]!.GetValue<long>(), Value(result, "cada.lights"));
            Assert.Equal(0x4032L, Value(result, "cada.random"));
        }
        else
        {
            Assert.Equal(raw, decoded); // a scan telegram is not encrypted
            Assert.Contains("Scan", result.Summary, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Rev1CorruptedCrcIsDecodedButMarkedUncertain()
    {
        var ad = Rev1Ad(Rows("rev1")[2]!);
        ad[^1] ^= 0x01; // inside the CRC16
        var result = Dissect(ad);
        Assert.Equal("cada", result.Protocol);
        Assert.NotEqual(0, (int)(result.Flags & NodeFlags.Inferred));
        Assert.NotEqual(0, (int)(result.Flags & NodeFlags.Warning));
        Assert.EndsWith("(CRC16 mismatch)", result.Summary, StringComparison.Ordinal); // the doubt is visible in text-only views
    }

    [Theory]
    [MemberData(nameof(Rev2Rows))]
    public void Rev2TelegramsAreDecoded(int index)
    {
        var row = Rows("rev2")[index]!;
        var result = Dissect(Rev2Ad(Bytes(row["telegram"]!.GetValue<string>())));
        Assert.Equal("cada", result.Protocol);
        Assert.Equal(0, (int)(result.Flags & (NodeFlags.Inferred | NodeFlags.Warning)));
        Assert.Contains(row["command"]!.GetValue<string>(), result.Summary, StringComparison.Ordinal);
        Assert.Equal(0xB920L, Value(result, "cada.device")); // bytes 20 B9, little endian
        if (row["throttle"] is { } throttle)
        {
            Assert.Equal(throttle.GetValue<long>(), Value(result, "cada.throttle"));
            Assert.Equal(row["steering"]!.GetValue<long>(), Value(result, "cada.steering"));
            Assert.Equal(row["lights"]!.GetValue<long>(), Value(result, "cada.lights"));
            Assert.Equal(row["sequence"]!.GetValue<long>(), Value(result, "cada.sequence"));
        }
    }

    [Fact]
    public void Rev2IosShapeCarriesSessionBytes()
    {
        var telegram = Bytes(Rows("rev2")[3]!["telegram"]!.GetValue<string>());
        byte[] session = [1, 2, 3, 4, 5, 6, 7, 8];
        var result = Dissect([0x02, 0x01, 0x1A, 0x1B, 0x03, 0xC0, 0x00, .. telegram, .. session]);
        Assert.Equal("cada", result.Protocol);
        Assert.Equal(session, Find(result.Roots, "cada.session")!.Value.Bytes.ToArray());
        Assert.Equal(128L, Value(result, "cada.throttle"));
    }

    [Fact]
    public void Rev2WrongChecksumIsMarkedUncertain()
    {
        var telegram = Bytes(Rows("rev2")[3]!["telegram"]!.GetValue<string>());
        telegram[10] ^= 0x01;
        var result = Dissect(Rev2Ad(telegram));
        Assert.Equal("cada", result.Protocol);
        Assert.NotEqual(0, (int)(result.Flags & NodeFlags.Warning));
        Assert.NotEqual(0, (int)(result.Flags & NodeFlags.Inferred));
        Assert.EndsWith("(checksum mismatch)", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void CarResponsesAreRecognised()
    {
        foreach (var row in Rows("responses"))
        {
            var result = Dissect(Bytes(row!["ad"]!.GetValue<string>()));
            Assert.Equal("cada", result.Protocol);
            Assert.Contains(row["contains"]!.GetValue<string>(), result.Summary, StringComparison.Ordinal);
            Assert.Equal(0, (int)(result.Flags & NodeFlags.Warning));
        }
    }

    [Fact]
    public void Rev1CarResponseWithoutStatusBitIsOnlyWeak()
    {
        var ad = Bytes(Rows("responses")[0]!["ad"]!.GetValue<string>());
        ad[8] = 0x01; // bit 6 of the status byte must be set
        var result = Dissect(ad);
        Assert.NotEqual(0, (int)(result.Flags & NodeFlags.Warning));
    }

    [Fact]
    public void ForeignAdvertisingIsNotClaimed()
    {
        var mouldKing = Dissect([0x02, 0x01, 0x06, 0x1B, 0xFF, 0xF0, 0xFF, .. Bytes("6D B6 43 CF 7E 8F 47 11 4F 66 59 B8 51 FA 2A E1 FC F9 13 14 15 16 17 18")]);
        Assert.NotEqual("cada", mouldKing.Protocol);
        var rev1 = Rev1Ad(Rows("rev1")[0]!);
        Assert.StartsWith("ll", Dissect(rev1[..30]).Protocol, StringComparison.Ordinal); // wrong length
        rev1[3] = 0x1A; // other AD length byte
        Assert.StartsWith("ll", Dissect(rev1).Protocol, StringComparison.Ordinal);
    }

    [Fact]
    public void RandomPayloadsInTheCaDAShapesNeverThrow()
    {
        var random = new Random(7);
        byte[][] heads = [[0x02, 0x01, 0x06, 0x1B, 0xFF, 0x00, 0xC2], [0x02, 0x01, 0x1A, 0x1B, 0x03, 0xC0, 0x00], [0x02, 0x01, 0x06, 0x13, 0xFF, 0x00, 0xC2], [0x02, 0x01, 0x06, 0x13, 0xFF, 0xF0, 0xFF, 0x75]];
        for (var i = 0; i < 400; i++)
        {
            var head = heads[i % heads.Length];
            var ad = new byte[head.Length <= 7 && i % 4 == 2 ? 23 : 31];
            random.NextBytes(ad);
            head.CopyTo(ad, 0);
            if (i % 2 == 0)
            {
                Bytes("EE 1B C8 AF 9F 3C").CopyTo(ad, 7); // looks like a revision 1 identifier, content is noise
            }

            var result = Dissect(ad);
            Assert.NotNull(result.Summary);
        }
    }
}
