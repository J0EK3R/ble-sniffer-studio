// Tests of the MK4.0 and SCM8 handset dissector with the complete frames of the public documentation
// (tests/vectors/dissect/xn-handsets-documented.json) plus synthetic variations built with the frame encoder.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.Protocol;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Dissectors.Tests;

/// <summary>
/// XN297L handset frames, whole path: captured line in, frame layer and device protocol out.
/// </summary>
public class XnHandsetTests
{
    // Promiscuous capture of 5 byte addresses with the length found through the CRC, as the sniffer is used for handsets.
    private static readonly DecodeContext Context = new(1, "xn297l", 5, 0, true, true);

    private static (DissectedFrame Tree, Model.Frame Frame) Dissect(string hex)
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        rig.SetContext(Context);
        var frame = rig.Feed($"P 1000 11 -50 {hex}")!;
        return (rig.Service.Dissect(frame), frame);
    }

    private static string Encode(string address, string payload) =>
        Convert.ToHexString(Xn297l.EncodeFrame(Convert.FromHexString(address), Convert.FromHexString(payload), true, true));

    public static IEnumerable<object[]> Documented() =>
        Vectors.Load("dissect/xn-handsets-documented.json")["frames"]!.AsArray().Select((_, i) => new object[] { i });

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

    [Theory]
    [MemberData(nameof(Documented))]
    public void DocumentedFramesAreDecodedToAddressAndPayload(int index)
    {
        var row = Vectors.Load("dissect/xn-handsets-documented.json")["frames"]![index]!;
        var (tree, frame) = Dissect(row["onair"]!.GetValue<string>().Replace(" ", ""));
        Assert.True(frame.CrcOk); // the CRC of the documented frame is right: scrambler, bit order and CRC agree with the documentation
        Assert.Equal(row["address"]!.GetValue<string>(), frame.Decoded.Str("addr"));
        Assert.Equal(row["payload"]!.GetValue<string>(), frame.Decoded.Str("payload"));
        Assert.Equal(row["device"]!.GetValue<string>(), tree.Protocol);
        Assert.Equal(NodeFlags.None, tree.Flags & (NodeFlags.Warning | NodeFlags.Inferred));
        Assert.Equal(row["phase"]!.GetValue<string>(), Find(tree.Roots, row["device"]!.GetValue<string>() + ".phase")!.Value.Text);
    }

    [Fact]
    public void Mk4NeutralControlFrameShowsSixNeutralChannels()
    {
        var (tree, _) = Dissect("71 0F 55 ED DF 90 86 09 7E 32 67 0C AF 8D 89 13 2C 1F".Replace(" ", ""));
        Assert.Equal("MK4.0 handset - Control id 43eb CH1=0 CH2=0 CH3=0 CH4=0 CH5=0 CH6=0", tree.Summary);
        Assert.Equal(0UL, Find(tree.Roots, "mk4remote.ch3")!.Value.Number);
    }

    [Fact]
    public void Scm8ControlValuesFollowTheDocumentedMapping()
    {
        // stick A full up (FF), stick B full down (00), button E1 (B6 = 01), toggle bits 0B
        var (tree, _) = Dissect(Encode("E48C545690", "225BFF008080010B"));
        Assert.Equal("SCM8 handset - Control id 225b A=+127 B=-128 C=0 D=0 buttons=E1 toggles=0x0B", tree.Summary);
        Assert.Contains("buttons=F1", Dissect(Encode("E48C545690", "225B80808080" + "0804")).Tree.Summary, StringComparison.Ordinal);
        Assert.Contains("buttons=F2", Dissect(Encode("E48C545690", "225B80808080" + "0404")).Tree.Summary, StringComparison.Ordinal);
        Assert.Contains("buttons=H1", Dissect(Encode("E48C545690", "225B80808080" + "8004")).Tree.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void BrokenCrcIsNotClaimedAsHandset()
    {
        var hex = "71 0F 55 73 E7 1F 66 61 F8 3F 67 0C AF 8D 88 32 A5 30".Replace(" ", "");
        var (tree, frame) = Dissect(hex[..^1] + "1"); // last CRC nibble changed: the decoder finds no length with a valid CRC
        Assert.False(frame.CrcOk);
        Assert.Equal("", tree.Protocol); // plain frame, no device protocol
    }

    [Fact]
    public void ForeignAddressesAndLengthsAreNotClaimed()
    {
        Assert.Equal("xn297l", Dissect(Encode("C1C2C3C4C5", "7D0034888888")).Tree.Protocol);
        Assert.Equal("xn297l", Dissect(Encode("E48C545690", "225B80808080")).Tree.Protocol); // right address, wrong payload length
        Assert.Equal("xn297l", Dissect(Encode("E4834A5834", "225B01")).Tree.Protocol); // bind frames end with a zero byte
        Assert.Equal("xn297l", Dissect(Encode("8C6CDB6E0E", "43EB80808080")).Tree.Protocol);
    }

    [Fact]
    public void FrameLayerShowsFrequencyAddressPayloadAndCrc()
    {
        var (tree, _) = Dissect(Encode("C1C2C3C4C5", "7D0034888888"));
        Assert.Equal("xn297l", tree.Protocol);
        Assert.Equal("2411", Find(tree.Roots, "xn.frequency")!.Display!.Split(' ')[0]);
        Assert.Equal("C1C2C3C4C5", Find(tree.Roots, "xn.addr")!.Display);
        Assert.Equal(6UL, Find(tree.Roots, "xn.plen")!.Value.Number);
        Assert.Contains("correct", Find(tree.Roots, "xn.crc")!.Display, StringComparison.Ordinal);
    }

    [Fact]
    public void FrameWithoutDecodedPayloadStaysPlain()
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        rig.SetContext(Context with { Raw = true });
        var tree = rig.Service.Dissect(rig.Feed("P 1000 11 -50 710F55AABBCCDD")!);
        Assert.Equal("xn", tree.Roots[0].Abbrev);
    }
}
