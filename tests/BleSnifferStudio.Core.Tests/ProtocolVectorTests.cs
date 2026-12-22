// Golden-vector tests of the protocol layer: every expected value was produced by the Python bridge.

using System.Text.Json.Nodes;
using BleSnifferStudio.Protocol;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Compares the C# protocol code with the vectors in <c>protocol.json</c>.
/// </summary>
public class ProtocolVectorTests
{
    private static readonly JsonNode V = Vectors.Load("protocol.json");

    /// <summary>
    /// Scrambler sequence starts with the documented bytes.
    /// </summary>
    [Fact]
    public void ScrambleSequenceMatches()
    {
        var expected = V["scramble16"]!.AsArray().Select(n => (byte)n!.GetValue<int>()).ToArray();
        Assert.Equal(expected, Xn297l.ScrambleTable(16));
        Assert.Equal(new byte[] { 0xE3, 0xB1, 0x4B, 0xEA, 0x85, 0xBC }, Xn297l.ScrambleTable(6));
    }

    /// <summary>
    /// CRC-16 values.
    /// </summary>
    [Fact]
    public void CrcMatches()
    {
        foreach (var c in V["crc"]!.AsArray())
        {
            Assert.Equal(c!["crc"]!.GetValue<int>(), Xn297l.Crc16Genibus(Vectors.Hex(c["hex"]!.GetValue<string>())));
        }
    }

    /// <summary>
    /// Address conversion to the on-air form.
    /// </summary>
    [Fact]
    public void AddressToOnAirMatches()
    {
        foreach (var c in V["address_on_air"]!.AsArray())
        {
            var tx = Vectors.Hex(c!["tx"]!.GetValue<string>());
            Assert.Equal(c["hex"]!.GetValue<string>(), Convert.ToHexString(Xn297l.AddressToOnAir(tx, c["scrambled"]!.GetValue<bool>())));
        }
    }

    /// <summary>
    /// Frame decoding with known and searched payload length.
    /// </summary>
    [Fact]
    public void DecodeFrameMatches()
    {
        foreach (var c in V["decode_frame"]!.AsArray())
        {
            var result = Xn297l.DecodeFrame(Vectors.Hex(c!["raw"]!.GetValue<string>()), c["addr_len"]!.GetValue<int>(),
                c["payload_len"]!.GetValue<int>(), true);
            var exp = c["result"];
            if (exp is null)
            {
                Assert.Null(result);
                continue;
            }

            Assert.NotNull(result);
            Assert.Equal(exp["address_tx"]!.GetValue<string>(), Convert.ToHexString(result.AddressTx));
            Assert.Equal(exp["payload"]!.GetValue<string>(), Convert.ToHexString(result.Payload));
            Assert.Equal(exp["payload_len"]!.GetValue<int>(), result.PayloadLen);
            Assert.Equal(exp["crc_rx"]!.GetValue<int>(), result.CrcRx);
            Assert.Equal(exp["crc_calc"]!.GetValue<int>(), result.CrcCalc);
            Assert.Equal(exp["crc_ok"]!.GetValue<bool>(), result.CrcOk);
        }
    }

    /// <summary>
    /// Option parsers return the same values and error texts as Python.
    /// </summary>
    [Fact]
    public void ParsersMatch()
    {
        Check("channels", t => Xn297l.ParseChannels(t), (n, r) => Assert.Equal(n!.AsArray().Select(x => x!.GetValue<int>()), r));
        Check("adv_hops", t => Xn297l.ParseAdvHop(t), (n, r) => Assert.Equal(n!.AsArray().Select(x => x!.GetValue<int>()), r));
        Check("follows", Xn297l.ParseFollow, (n, r) => Assert.Equal(n!.GetValue<string>(), r));
        Check("rssis", Xn297l.ParseRssi, (n, r) => Assert.Equal(n!.GetValue<int>(), r));
    }

    // Runs one parser over a vector list; "channels" or "value" holds the expected result, "error" the message.
    private static void Check<T>(string set, Func<string, T> parse, Action<JsonNode?, T> assertValue)
    {
        foreach (var c in V[set]!.AsArray())
        {
            var text = c!["text"]!.GetValue<string>();
            if (c["error"] is { } error)
            {
                var ex = Assert.Throws<ProtocolFormatException>(() => parse(text));
                Assert.Equal(error.GetValue<string>(), ex.Message);
            }
            else
            {
                assertValue(c["channels"] ?? c["value"], parse(text));
            }
        }
    }

    /// <summary>
    /// Advertising PDU parsing.
    /// </summary>
    [Fact]
    public void AdvPacketsMatch()
    {
        foreach (var c in V["adv_packets"]!.AsArray())
        {
            var pdu = BleAdvParser.ParseAdvPacket(Vectors.Hex(c!["hex"]!.GetValue<string>()));
            var exp = c["result"];
            if (exp is null)
            {
                Assert.Null(pdu);
                continue;
            }

            Assert.NotNull(pdu);
            Assert.Equal(exp["type"]!.GetValue<string>(), pdu.TypeName);
            Assert.Equal(exp["tx"]!.GetValue<int>(), pdu.TxAdd);
            Assert.Equal(exp["rx"]!.GetValue<int>(), pdu.RxAdd);
            Assert.Equal(exp["chsel"]!.GetValue<int>(), pdu.ChSel);
            Assert.Equal(exp["length"]!.GetValue<int>(), pdu.Length);
            Assert.Equal(exp["adv"]?.GetValue<string>(), pdu.AdvAddr);
            Assert.Equal(exp["target"]?.GetValue<string>(), pdu.TargetAddr);
            Assert.Equal(exp["name"]?.GetValue<string>(), pdu.Name);
            Assert.Equal(exp["connectable"]!.GetValue<bool>(), pdu.Connectable);
        }
    }

    /// <summary>
    /// Data channel PDU descriptions.
    /// </summary>
    [Fact]
    public void DataDescriptionsMatch()
    {
        foreach (var c in V["describe_data"]!.AsArray())
        {
            Assert.Equal(c!["text"]!.GetValue<string>(), BleAdvParser.DescribeDataPdu(Vectors.Hex(c["hex"]!.GetValue<string>())));
        }
    }

    /// <summary>
    /// Pseudo headers (BLE and XN297L) are byte identical.
    /// </summary>
    [Fact]
    public void PseudoHeadersMatch()
    {
        foreach (var c in V["rf_channels"]!.AsArray())
        {
            Assert.Equal(c!["rf"]!.GetValue<int>(), BlePhdr.RfChannel(c["ch"]!.GetValue<int>()));
        }

        foreach (var c in V["phdr"]!.AsArray())
        {
            var bytes = BlePhdr.Build(c!["ch"]!.GetValue<int>(), c["rssi"]!.GetValue<int>(), BlePhdr.AdvAccessAddress,
                c["crc"]!.GetValue<bool>(), c["phy"]!.GetValue<int>(), c["type"]!.GetValue<int>());
            Assert.Equal(c["hex"]!.GetValue<string>(), Convert.ToHexString(bytes));
        }

        foreach (var c in V["pseudo_header"]!.AsArray())
        {
            var p = c!["params"]!;
            var ctx = new DecodeContext(1, "xn297l", p["addr_len"]!.GetValue<int>(), p["payload_len"]!.GetValue<int>(),
                p["scrambled"]!.GetValue<bool>(), p["promiscuous"]!.GetValue<bool>(), p["raw"]!.GetValue<bool>(), p["rate"]!.GetValue<int>());
            var bytes = Xn297l.PseudoHeader(ctx, c["ch"]!.GetValue<int>(), c["rssi"]!.GetValue<int>(), c["t_us"]!.GetValue<long>());
            Assert.Equal(c["hex"]!.GetValue<string>(), Convert.ToHexString(bytes));
        }
    }

    /// <summary>
    /// The unwrapper keeps counting across 2^32 and ignores small backward steps.
    /// </summary>
    [Fact]
    public void TimeUnwrapperMatches()
    {
        var u = new TimeUnwrapper();
        foreach (var c in V["unwrap"]!.AsArray())
        {
            Assert.Equal(c!["out"]!.GetValue<long>(), u.Unwrap(c["t"]!.GetValue<long>()));
        }
    }

    /// <summary>
    /// Malformed firmware lines are rejected instead of throwing.
    /// </summary>
    [Theory]
    [InlineData("B 1 2 3")]
    [InlineData("B 5 40 -50 1 01 0 D6BE898E4000ABCDEF")]
    [InlineData("B x 1 -50 1 01 0 D6BE898E4000ABCDEF")]
    [InlineData("B 5 1 -50 1 01 0 ZZ")]
    [InlineData("B 5 1 -50 1 01 0 D6BE898E4000AB")]
    [InlineData("P 1 2 3 zz")]
    [InlineData("P 1 2 3")]
    [InlineData("")]
    public void MalformedLinesGiveNull(string line)
    {
        Assert.Null(LineProtocol.ParseBleLine(line));
        Assert.Null(LineProtocol.ParsePacketLine(line));
    }

    /// <summary>
    /// Wrapping across 2^32 in a long stream stays monotonic.
    /// </summary>
    [Fact]
    public void UnwrapIsMonotonicAcrossManyWraps()
    {
        var u = new TimeUnwrapper();
        long last = -1;
        for (long t = 0; t < 3L * 4294967296L; t += 1_000_000_000)
        {
            var value = u.Unwrap(t & 0xFFFFFFFFL);
            Assert.True(value > last);
            last = value;
        }
    }
}
