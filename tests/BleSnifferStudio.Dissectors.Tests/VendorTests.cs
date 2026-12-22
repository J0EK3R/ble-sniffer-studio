// Tests of the vendor advertising dissectors with vectors from independent sources:
//   advertising-golden.json     Info lines of the team's own Wireshark dissector for its test captures
//   advertising-documented.json test vector tables of the public protocol documentation
// plus negative and robustness tests (foreign advertising must never be labelled as a vendor protocol).

using System.Text.Json.Nodes;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Dissectors.Tests;

/// <summary>
/// Whole-pipeline tests: advertising packet in, summary and tree out.
/// </summary>
public class VendorTests
{
    // Address of the advertiser in the test packets (the vectors carry none).
    private const string AdvA = "BBAA99887766";

    private static DissectedFrame Dissect(byte[] ad, byte header0 = 0x00)
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        var frame = rig.Feed("B 1000 37 -50 1 01 0 " + Lines.AdvHex(header0, [.. Convert.FromHexString(AdvA), .. ad]))!;
        return rig.Service.Dissect(frame);
    }

    private static bool IsVendor(DissectedFrame d) => !d.Protocol.StartsWith("ll", StringComparison.Ordinal);

    public static IEnumerable<object[]> GoldenFrames() =>
        Vectors.Load("dissect/advertising-golden.json")["frames"]!.AsArray().Select(f => new object[] { f!["id"]!.GetValue<string>() });

    private static JsonNode GoldenFrame(string id) =>
        Vectors.Load("dissect/advertising-golden.json")["frames"]!.AsArray().First(f => f!["id"]!.GetValue<string>() == id)!;

    [Theory]
    [MemberData(nameof(GoldenFrames))]
    public void GoldenInfoLinesAreReproduced(string id)
    {
        var frame = GoldenFrame(id);
        var header0 = Convert.FromHexString(frame["pdu_header"]!.GetValue<string>())[0];
        var result = Dissect(Vectors.Hex(frame["ad"]!.GetValue<string>()), header0);
        var info = frame["expected_info"]!.GetValue<string>();
        var expected = info[(info.IndexOf(" - ", StringComparison.Ordinal) + 3)..]; // the platform label is replaced by the frame shape
        // two captured frames carry a CRC16 that does not match their datagram: decoded, but shown as uncertain (also in the text)
        var uncertain = id is "shape-capture-2-15" or "shape-capture-2-35";
        Assert.Equal(uncertain ? expected + " (CRC16 mismatch)" : expected, result.Summary);
        var expectedFlags = uncertain ? NodeFlags.Inferred | NodeFlags.Warning : NodeFlags.None;
        Assert.Equal(expectedFlags, result.Flags & (NodeFlags.Inferred | NodeFlags.Malformed | NodeFlags.Warning));
    }

    public static IEnumerable<object[]> DocumentedVectors() =>
        Vectors.Load("dissect/advertising-documented.json")["vectors"]!.AsArray().Select((v, i) => new object[] { i });

    // Advertising data of a documented vector: flags, the shape's AD header, the encoded payload and the filler.
    private static byte[] BuildAd(JsonNode v)
    {
        var encoded = Vectors.Hex(v["encoded"]!.GetValue<string>().Replace(" ", ""));
        var powerBox = v["doc"]!.GetValue<string>().StartsWith("PowerBox", StringComparison.Ordinal);
        var android = v["platform"]!.GetValue<string>() == "Android";
        var head = (powerBox, android) switch
        {
            (true, true) => new byte[] { 0x02, 0x01, 0x06, 0x15, 0xFF, 0x00, 0xFF },
            (true, false) => [0x02, 0x01, 0x1A, 0x02, 0x0A, 0x0C, 0x15, 0x03],
            (false, true) => [0x02, 0x01, 0x06, 0x1B, 0xFF, 0xF0, 0xFF],
            (false, false) => [0x02, 0x01, 0x1A, 0x1B, 0x03],
        };
        var padding = v["padding"] is { } p ? Vectors.Hex(p.GetValue<string>().Replace(" ", "")) : [];
        var ad = new List<byte>([.. head, .. encoded, .. padding]);
        if (v["padding"] is null && !powerBox)
        {
            // the table omits the filler: continue the counting pattern up to the 31 byte advertising data
            var next = android ? ad.Count - 6 : 0x12;
            while (ad.Count < 31)
            {
                ad.Add((byte)next++);
            }
        }

        return [.. ad];
    }

    [Theory]
    [MemberData(nameof(DocumentedVectors))]
    public void DocumentedVectorsAreDecodedToTheirTelegram(int index)
    {
        var v = Vectors.Load("dissect/advertising-documented.json")["vectors"]![index]!;
        var result = Dissect(BuildAd(v));
        var expectedRaw = Vectors.Hex(v["raw"]!.GetValue<string>().Replace(" ", ""));
        Assert.True(IsVendor(result), v["doc"] + " " + v["raw"]);
        Assert.Equal(expectedRaw, result.Buffer(1).ToArray()); // buffer 1 is the decoded datagram
        Assert.Equal(0, (int)(result.Flags & NodeFlags.Inferred));
        var crc = Convert.ToUInt16(v["crc16"]?.GetValue<string>() ?? "0", 16);
        if (crc != 0)
        {
            var node = Find(result.Roots, v["doc"]!.GetValue<string>().StartsWith("PowerBox", StringComparison.Ordinal) ? "powerbox.crc16" : "mouldking.crc16");
            Assert.Equal((ulong)crc, node.Value.Number);
        }
    }

    private static FieldNode Find(IEnumerable<FieldNode> nodes, string abbrev)
    {
        foreach (var node in nodes)
        {
            if (node.Abbrev == abbrev)
            {
                return node;
            }

            if (node.Children.Count > 0 && FindOrNull(node.Children, abbrev) is { } inner)
            {
                return inner;
            }
        }

        throw new InvalidOperationException("no field " + abbrev);
    }

    private static FieldNode? FindOrNull(IEnumerable<FieldNode> nodes, string abbrev)
    {
        try
        {
            return Find(nodes, abbrev);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // A valid frame to mutate in the negative tests (Android shape, MK4.0/MK5.0 connect).
    private static byte[] ValidAd() => Vectors.Hex(GoldenFrame("shape-capture-1-01")["ad"]!.GetValue<string>());

    [Fact]
    public void ForeignAdvertisingIsNotLabelledAsVendorProtocol()
    {
        // typical advertisements: flags + complete name, iBeacon-like manufacturer data, a 31 byte service data structure
        byte[][] foreign =
        [
            [2, 1, 6, 5, 9, .. "Test"u8],
            [2, 1, 6, 0x1A, 0xFF, 0x4C, 0x00, 0x02, 0x15, .. new byte[16], 0, 1, 0, 2, 0xC5],
            [2, 1, 6, 0x1B, 0xFF, 0xF0, 0xFF, .. new byte[24]],
            [2, 1, 6, 0x1B, 0x03, .. new byte[26]],
            [.. new byte[31]],
        ];
        foreach (var ad in foreign)
        {
            Assert.False(IsVendor(Dissect(ad)), Convert.ToHexString(ad));
        }
    }

    [Fact]
    public void WrongLengthOrIdentifierIsNotRecognised()
    {
        var ad = ValidAd();
        Assert.False(IsVendor(Dissect(ad[..30])));
        var changed = (byte[])ad.Clone();
        changed[9] ^= 0xFF; // inside the fixed identifier
        Assert.False(IsVendor(Dissect(changed)));
    }

    [Fact]
    public void DamagedPayloadIsShownAsUncertain()
    {
        var ad = ValidAd();
        ad[20] ^= 0x04; // one bit inside the data, shape and identifier stay intact
        var result = Dissect(ad);
        Assert.True(IsVendor(result)); // the shape still matches
        Assert.NotEqual(0, (int)(result.Flags & NodeFlags.Inferred)); // but the frame is marked as a guess
        Assert.NotEqual(0, (int)(result.Flags & NodeFlags.Warning)); // and names the failed check
        Assert.EndsWith("(CRC16 mismatch)", result.Summary); // the packet list shows no flags, so the text says it too
    }

    // Dissects the golden frame whose expected Info line contains <paramref name="marker"/>.
    private static DissectedFrame DissectByInfo(string marker)
    {
        var frame = Vectors.Load("dissect/advertising-golden.json")["frames"]!.AsArray().First(f => f!["expected_info"]!.GetValue<string>().Contains(marker))!;
        return Dissect(Vectors.Hex(frame["ad"]!.GetValue<string>()), Convert.FromHexString(frame["pdu_header"]!.GetValue<string>())[0]);
    }

    [Fact]
    public void NibbleChannelsAreReadFromTheDatagram()
    {
        // golden Info: "JIE-STAR 8CH[1] Command - Cmd[41] ID[39 2f] 90 00 00 00" -> port A nibble 9, all others stop
        var result = DissectByInfo("JIE-STAR 8CH[1] Command - Cmd[41] ID[39 2f] 90 00 00 00");
        var a = Find(result.Roots, "mouldking.port.a");
        Assert.Equal(9UL, a.Value.Number);
        Assert.Equal("forward 1/7", a.Display);
        Assert.Equal("stop", Find(result.Roots, "mouldking.port.h").Display);
    }

    [Fact]
    public void ByteChannelsAreReadFromTheDatagram()
    {
        // golden Info: "MK6.0[1] Command - Cmd[61] ID[78 5f] 88 80 80 80 80 80" -> port A forward a little, others stop
        var result = DissectByInfo("MK6.0[1] Command - Cmd[61] ID[78 5f] 88 80 80 80 80 80");
        Assert.Equal(0x88UL, Find(result.Roots, "mouldking.port.a").Value.Number);
        Assert.StartsWith("forward", Find(result.Roots, "mouldking.port.a").Display);
        Assert.Equal("stop", Find(result.Roots, "mouldking.port.f").Display);
    }

    [Fact]
    public void VendorFrameGetsADecodedMqttMessage()
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        var ad = Vectors.Hex(GoldenFrame("shape-capture-1-01")["ad"]!.GetValue<string>());
        var frame = rig.Feed("B 1000 37 -50 1 01 0 " + Lines.AdvHex(0x00, [.. Convert.FromHexString(AdvA), .. ad]))!;
        var tree = rig.Service.Dissect(frame);
        Assert.Equal("t/decoded/ble/667788" + "99aabb", BleSnifferStudio.Mqtt.MqttTopics.DecodedTopic("t", frame, tree));
        var payload = JsonNode.Parse(BleSnifferStudio.Mqtt.MqttTopics.DecodedPayload(frame, tree))!;
        Assert.Equal("mouldking", payload["proto"]!.GetValue<string>());
        Assert.Equal("MouldKing - MK4.0/MK5.0 Connect - Cmd[ad] ID[78 5f]", payload["summary"]!.GetValue<string>());
        Assert.NotNull(payload["vendor"]);
    }

    [Fact]
    public void UncertainVendorFrameIsMarkedInTheMqttMessage()
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        var ad = ValidAd();
        ad[20] ^= 0x04; // CRC16 no longer matches
        var frame = rig.Feed("B 1000 37 -50 1 01 0 " + Lines.AdvHex(0x00, [.. Convert.FromHexString(AdvA), .. ad]))!;
        var payload = JsonNode.Parse(BleSnifferStudio.Mqtt.MqttTopics.DecodedPayload(frame, rig.Service.Dissect(frame)))!;
        var flags = payload["flags"]!.AsArray().Select(f => f!.GetValue<string>()).ToList();
        Assert.Contains("inferred", flags);
        Assert.Contains("warning", flags);
    }

    [Fact]
    public void FieldsAreFilterable()
    {
        var catalog = new DissectionService(_ => null, new TestClock(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, [new DissectorsModule()]).Catalog;
        foreach (var name in new[] { "mouldking.cmd", "mouldking.id", "mouldking.port.h", "powerbox.crc16", "powerbox.data" })
        {
            Assert.Contains(name, catalog.Names);
        }
    }

    [Fact]
    public void RandomAdvertisingNeverThrowsInStrictMode()
    {
        var random = new Random(42);
        var valid = ValidAd();
        for (var i = 0; i < 3000; i++)
        {
            var ad = i % 2 == 0 ? random.GetItems(valid, random.Next(0, 40)) : (byte[])valid.Clone();
            if (i % 2 == 1)
            {
                ad[random.Next(ad.Length)] = (byte)random.Next(256); // mutated copy of a valid frame
            }

            Dissect(ad); // strict mode throws when a dissector violates the range invariants
        }
    }
}
