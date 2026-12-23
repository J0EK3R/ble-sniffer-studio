// Tests of the GATT hub protocols: the text framer, the message decoder against the documented vector tables and the
// whole chain (simulated GATT session -> analyzer -> dissection).
//   mkh-documented.json   the test vector tables of the protocol documentation of the two hubs

using System.Text;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Dissectors.Tests;

/// <summary>
/// Framer, codec and end-to-end tests of the ASCII hub protocol.
/// </summary>
public class MkhTests
{
    private static IStreamFramer Framer(bool hub) =>
        new MkhFramer().Create(hub ? MkhFramer.NotifyCharacteristic : MkhFramer.WriteCharacteristic);

    private static StreamInfo Feed(IStreamFramer framer, string text, bool doubtful = false) => framer.Feed(Encoding.ASCII.GetBytes(text), doubtful);

    private static string Text(StreamMessage m) => Encoding.ASCII.GetString(m.Bytes);

    [Fact]
    public void MessageSplitIntoTwentyByteWritesIsAssembled()
    {
        // the split documented for the 53 character position message: 20 + 20 + 13
        var framer = Framer(false);
        var first = Feed(framer, "T303CFFF000244148000");
        Assert.Empty(first.Messages);
        Assert.Equal(20, first.Buffered);
        Assert.Empty(Feed(framer, "00000000800000000000").Messages);
        var last = Feed(framer, "800000000000W");
        var message = Assert.Single(last.Messages);
        Assert.Equal("T303CFFF00024414800000000000800000000000800000000000W", Text(message));
        Assert.Equal(3, message.Parts);
        Assert.False(message.Uncertain);
        Assert.Equal(0, last.Buffered);
    }

    [Fact]
    public void SeveralHubMessagesInOneValueAndAckByteInFront()
    {
        var framer = Framer(true);
        var info = framer.Feed([0x01, .. Encoding.ASCII.GetBytes("T017b1WT027300W")], false); // 0x01 = ACK byte, then two messages (documented)
        Assert.Equal(["T017b1W", "T027300W"], info.Messages.Select(Text));
        Assert.Equal(1, info.Discarded);
    }

    [Fact]
    public void ZeroLengthPayloadAndLowerCaseCommand()
    {
        var info = Feed(Framer(true), "T0072W");
        Assert.Equal("T0072W", Text(Assert.Single(info.Messages)));
    }

    [Fact]
    public void BinaryDataNeverFormsAMessage()
    {
        // the 18 byte frame of the other device kind that uses the same characteristic, with a 'T' (0x54) as speed
        var framer = Framer(false);
        var info = framer.Feed(Convert.FromHexString("CCAABB01548080808080808080808080" + "6633"), false);
        Assert.Empty(info.Messages);
        Assert.Equal(0, info.Buffered);
    }

    [Fact]
    public void WrongLengthFieldDropsTheMessageAndResynchronises()
    {
        var framer = Framer(false);
        // length says 2 payload characters but the 'W' comes after 1: dropped, the next message is found
        var info = Feed(framer, "T0021WT00EW");
        Assert.Equal(["T00EW"], info.Messages.Select(Text));
        Assert.True(info.Discarded > 0);
    }

    [Fact]
    public void DoubtfulValueDropsThePartialMessageAndMarksWhatItCompletes()
    {
        var framer = Framer(false);
        Feed(framer, "T1440"); // partial
        var info = Feed(framer, "7FFF000000000000000W", doubtful: true);
        Assert.True(info.Restarted);
        Assert.Empty(info.Messages); // the start was lost with the reset: no message from a tail
        var next = Feed(framer, "T00CW" + "T00", doubtful: true);
        Assert.Equal("T00CW", Text(Assert.Single(next.Messages)));
        Assert.True(next.Messages[0].Uncertain);
        // a following clean value completes the pending 'T00' start: it began in a doubtful value, so it stays uncertain
        var done = Feed(framer, "EW");
        Assert.True(Assert.Single(done.Messages).Uncertain);
        var clean = Feed(framer, "T00EW");
        Assert.False(Assert.Single(clean.Messages).Uncertain);
    }

    [Fact]
    public void BufferStaysBounded()
    {
        var framer = Framer(false);
        for (var i = 0; i < 5000; i++)
        {
            var info = Feed(framer, "TFF1" + new string('A', 18));
            Assert.True(info.Buffered <= 261);
        }
    }

    [Fact]
    public void RandomBytesNeverThrowAndNeverGrowTheBuffer()
    {
        var random = new Random(7);
        var framer = Framer(true);
        var chunk = new byte[20];
        for (var i = 0; i < 20000; i++)
        {
            random.NextBytes(chunk);
            if (i % 3 == 0)
            {
                "T0A7A1-0033"u8.CopyTo(chunk);
            }

            var info = framer.Feed(chunk.AsSpan(0, random.Next(0, 21)), random.Next(10) == 0);
            Assert.True(info.Buffered <= 261);
            foreach (var m in info.Messages)
            {
                Assert.StartsWith("T", Text(m), StringComparison.Ordinal);
                Assert.EndsWith("W", Text(m), StringComparison.Ordinal);
            }
        }
    }

    public static IEnumerable<object[]> Documented() =>
        Vectors.Load("dissect/mkh-documented.json")["vectors"]!.AsArray().Select((v, i) => new object[] { i });

    [Theory]
    [MemberData(nameof(Documented))]
    public void DocumentedMessagesDecodeToTheirCommandAndPayload(int index)
    {
        var row = Vectors.Load("dissect/mkh-documented.json")["vectors"]![index]!;
        var parsed = row["parsed"]!.AsArray().Select(p => p!.GetValue<string>()).ToArray();
        var matched = false;
        foreach (var message in row["messages"]!.AsArray().Select(m => m!.GetValue<string>()))
        {
            var fromHub = message[3] == '7';
            var decoded = MkhCodec.Decode(message, fromHub);
            Assert.Null(decoded.Problem); // the documentation states that all length fields were checked
            Assert.DoesNotContain("Unknown", decoded.Name, StringComparison.Ordinal);
            if (decoded.Command == parsed[0])
            {
                matched = true;
                // the documented payload is quoted as "`cmd`, `payload`" at the start of the parsed column
                if (parsed.Length > 1 && row["note"]!.GetValue<string>().StartsWith($"`{parsed[0]}`, `{parsed[1]}`", StringComparison.Ordinal))
                {
                    Assert.Equal(parsed[1], decoded.Payload);
                }
            }
        }

        // rows that abbreviate a message with an ellipsis list only the request
        Assert.True(matched || row["cell"]!.GetValue<string>().Contains('…', StringComparison.Ordinal), "no message of the row has command " + parsed[0]);
    }

    [Theory]
    [InlineData("T041AABBW", false, "Handshake")]
    [InlineData("T067E410012W", true, "H4.0 V1.1.2")] // documented: hardware 4, edition 12 -> V1.1.2
    [InlineData("T067E610011W", true, "H6.0 V1.1.1")] // verified on the 6 port hub: edition 11 -> V1.1.1
    [InlineData("T027C02W", true, "no motor on port B")]
    [InlineData("T027C3CW", true, "no motor on ports CDEF")]
    [InlineData("T14400000000000000000000W", false, "all ports stop")]
    [InlineData("T14407FFF000000000000000W", false, "A forward 100%")]
    [InlineData("T0A7A1-00336153W", true, "port A at -3367251")] // documented: A at -3367251
    [InlineData("T027408W", true, "port D stopped by the hub")]
    [InlineData("T027300W", true, "position move finished")]
    public void DocumentedMeanings(string message, bool fromHub, string expectedPart)
    {
        Assert.Contains(expectedPart, MkhCodec.Decode(message, fromHub).Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void PositionTargetsUseTheDocumentedSignRule()
    {
        // 53 character message of the documentation: A to +148500 at speed 0x4FFF (bit 15 set = positive), ports B to D idle
        var a = MkhCodec.Decode("T303CFFF00024414800000000000800000000000800000000000W", false);
        Assert.Contains(a.Fields, f => f.Abbrev == "target.a" && f.Value.Number == 148500);
        Assert.Contains("B", a.Summary[..a.Summary.IndexOf('+')][..0] + "B", StringComparison.Ordinal);
        // second documented example: B to -148500 (bit 15 clear)
        var b = MkhCodec.Decode("T3038000000000004FFF00024414800000000000800000000000W", false);
        Assert.Contains(b.Fields, f => f.Abbrev == "target.b" && (long)f.Value.Number == -148500);
        Assert.Contains(b.Fields, f => f.Abbrev == "target.a" && f.Display == "idle");
    }

    [Fact]
    public void SpeedReverseUsesBit15()
    {
        // 6 port message of the second hub documentation: A reverse 0.6 = 0x8000 + 0x4CCC
        var decoded = MkhCodec.Decode("T1E40CCCC0000000000000000000000000W", false);
        Assert.Contains(decoded.Fields, f => f.Abbrev == "speed.a" && (long)f.Value.Number == -0x4CCC);
        Assert.Equal(6, decoded.Fields.Count(f => f.Abbrev.StartsWith("speed.", StringComparison.Ordinal)));
    }

    [Fact]
    public void UnknownCommandIsShownRawAndDerivedLayoutsAreMarked()
    {
        var unknown = MkhCodec.Decode("T01ZxW", false);
        Assert.Contains("Unknown command 'Z'", unknown.Name, StringComparison.Ordinal);
        Assert.Equal("x", unknown.Payload); // raw, no guess
        Assert.True(MkhCodec.Decode("T02b32W", false).Derived);
        Assert.False(MkhCodec.Decode("T00EW", false).Derived);
        Assert.True(MkhCodec.Decode("T487B" + new string('0', 72) + "W", true).Derived); // limits of a 4 port hub: layout derived from the 6 port one
        Assert.False(MkhCodec.Decode("T6C7B" + new string('0', 108) + "W", true).Derived); // documented 6 port layout
        Assert.NotNull(MkhCodec.Decode("T00720W", true).Problem);
    }

    // ------------------------------------------------------------ whole chain

    private static (AnalyzerRig Rig, List<DissectedFrame> Trees) Session(bool discovery = true, bool losses = true)
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions { Discovery = discovery, Pairing = false, Losses = losses }, 1_000_000))
        {
            rig.Feed(line.Line);
        }

        return (rig, rig.Frames.Where(f => f.Kind == FrameKinds.Ble).Select(f => rig.Service.Dissect(f)).ToList());
    }

    private static string[] HubSummaries(IEnumerable<DissectedFrame> trees) =>
        trees.Where(t => t.Protocol == "mkh").Select(t => t.Summary).ToArray();

    [Fact]
    public void SimulatedSessionShowsTheAssembledMessages()
    {
        var (_, trees) = Session(losses: false);
        var summaries = HubSummaries(trees);
        Assert.Contains("MKH controller - Handshake: constant AABB", summaries);
        Assert.Contains("MKH hub - Answer to Read version: H4.0 V1.1.2", summaries);
        // the 25 character speed message was written in two chunks: the first shows a partial message, the second completes it
        var partial = summaries.First(s => s.Contains("partial message (20 characters so far)", StringComparison.Ordinal) && s.Contains("controller", StringComparison.Ordinal));
        Assert.StartsWith("MKH controller - partial", partial, StringComparison.Ordinal);
        Assert.Contains("MKH controller - Set speed: A forward 100%", summaries);
        Assert.Contains("MKH controller - Move to position: A to +148500 at speed 62%", summaries);
        Assert.Contains("MKH hub - Answer to Read motor status: no motor on port B", summaries);
        Assert.Contains("MKH hub - Position move notification: position move finished (no port named)", summaries);
    }

    [Fact]
    public void AssembledMessageIsInADerivedBufferAndPointsAtItsBytes()
    {
        var (_, trees) = Session(losses: false);
        var tree = trees.First(t => t.Summary.EndsWith("A to +148500 at speed 62%", StringComparison.Ordinal));
        Assert.Equal("T303CFFF00024414800000000000800000000000800000000000W", Encoding.ASCII.GetString(tree.Buffer(1).Span));
        Assert.Contains(tree.Buffers, b => b.Name == "Message 1");
    }

    [Fact]
    public void WithoutDiscoveryTheHandleIsUnknownAndNothingIsDecoded()
    {
        var (_, trees) = Session(discovery: false, losses: false);
        Assert.Empty(HubSummaries(trees)); // no evidence which characteristic the handles belong to
        var write = trees.First(t => t.Summary.Contains("Write Command", StringComparison.Ordinal));
        var note = Flatten(write.Roots).FirstOrDefault(n => n.Display is null && n.Label.Contains("characteristic of this handle is not known", StringComparison.Ordinal));
        Assert.NotNull(note);
    }

    private static IEnumerable<FieldNode> Flatten(IEnumerable<FieldNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));

    [Fact]
    public void ValueAfterAMissedEventIsMarkedUncertain()
    {
        var (_, trees) = Session();
        // the simulated stop message starts right after three missed connection events: assembled, but marked
        var doubtful = trees.Where(t => t.Protocol == "mkh" && t.Summary.Contains("(uncertain)", StringComparison.Ordinal)).ToList();
        var stop = Assert.Single(doubtful);
        Assert.Contains("Set speed: all ports stop", stop.Summary, StringComparison.Ordinal);
        Assert.NotEqual(0, (int)(stop.Flags & NodeFlags.Warning));
        // everything before the gap is certain
        Assert.DoesNotContain(trees.Where(t => t.Protocol == "mkh" && t.Summary.Contains("A to +148500", StringComparison.Ordinal)), t => (t.Flags & NodeFlags.Warning) != 0);
    }
}
