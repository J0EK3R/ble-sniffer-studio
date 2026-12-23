// Tests of the payload codec against the documented vectors (independent of this implementation).

using BleSnifferStudio.Dissectors;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Dissectors.Tests;

/// <summary>
/// The payload codec decodes every vector of the protocol documentation to its raw telegram and CRC.
/// </summary>
public class CodecTests
{
    // Platform shape rules documented next to the vectors: header offset and ctx2 per shape.
    private static int HeaderOffset(string platform) => platform == "Android" ? 15 : 13;

    public static IEnumerable<object[]> Documented() =>
        Vectors.Load("dissect/advertising-documented.json")["vectors"]!.AsArray().Select(v => new object[] { v!["doc"]!.GetValue<string>() + " " + v["raw"]!.GetValue<string>() + " " + v["platform"]!.GetValue<string>() + " " + v["ctx2"]!.GetValue<string>(),
        v["raw"]!.GetValue<string>(), v["platform"]!.GetValue<string>(), v["encoded"]!.GetValue<string>(), v["ctx2"]!.GetValue<string>(), v["crc16"]?.GetValue<string>() ?? "" });

    [Theory]
    [MemberData(nameof(Documented))]
    public void DocumentedVectorsDecodeToTheirRawTelegram(string label, string raw, string platform, string encoded, string ctx2, string crc16)
    {
        var telegram = Vectors.Hex(raw.Replace(" ", ""));
        var payload = Vectors.Hex(encoded.Replace(" ", ""));
        var decoded = AdvPayloadCodec.Decode(payload, HeaderOffset(platform), telegram.Length, Convert.ToByte(ctx2, 16));
        Assert.NotNull(decoded);
        Assert.Equal(telegram, decoded.Data);
        Assert.True(decoded.SeedOk, label);
        Assert.True(decoded.CrcOk, label);
        if (crc16.Length > 0)
        {
            Assert.Equal(Convert.ToUInt16(crc16, 16), decoded.StoredCrc); // the CRC value printed in the documentation
        }
    }

    [Fact]
    public void WrongParametersAreNotAcceptedAsValid()
    {
        var payload = Vectors.Hex("6DB643CF7E8F47114F6659B851FA2AE1FCF9");
        Assert.True(AdvPayloadCodec.Decode(payload, 15, 8, 0x25)!.CrcOk);
        Assert.False(AdvPayloadCodec.Decode(payload, 15, 8, 0x26)!.CrcOk);
        Assert.False(AdvPayloadCodec.Decode(payload, 13, 8, 0x25)!.SeedOk);
        Assert.Null(AdvPayloadCodec.Decode(payload[..10], 15, 8, 0x25));
    }
}
