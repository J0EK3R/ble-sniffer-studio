// Tests of the DIY module frame against the seven frames the protocol documentation lists (with the worked checksum examples).

using BleSnifferStudio.Dissection;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Dissectors.Tests;

/// <summary>
/// Binary 18 byte frame on characteristic 0xAE3B.
/// </summary>
public class DiyTests
{
    // A discovered connection (characteristic AE3B at value handle 0x000C) and the dissected tree of one write to it.
    private static DissectedFrame Write(byte[] value, bool discovered = true)
    {
        var rig = new AnalyzerRig([new DissectorsModule()]);
        rig.Connect();
        var sn = new[] { 0, 0 };
        if (discovered)
        {
            rig.Att("M->S", sn, [0x08, 0x01, 0x00, 0xFF, 0xFF, 0x03, 0x28], 1);
            rig.Att("S->M", sn, [0x09, 0x07, 0x0B, 0x00, 0x04, 0x0C, 0x00, 0x3B, 0xAE, 0x0D, 0x00, 0x10, 0x0E, 0x00, 0x3C, 0xAE], 2);
        }

        return rig.Service.Dissect(rig.Att("M->S", sn, [0x52, 0x0C, 0x00, .. value], 3));
    }

    [Fact]
    public void DocumentedFramesAreRecognisedWithCorrectChecksum()
    {
        foreach (var (hex, meaning) in DocumentedExact())
        {
            var tree = Write(Convert.FromHexString(hex));
            Assert.Equal("mkdiy", tree.Protocol);
            Assert.Equal(NodeFlags.None, tree.Flags & (NodeFlags.Warning | NodeFlags.Inferred | NodeFlags.Malformed));
            Assert.Equal(meaning, tree.Summary); // offsets from the neutral value 0x80 as the documentation lists the frames
        }
    }

    // The seven frames of the documentation (checksum correct for all) and what each one means there.
    private static IEnumerable<(string Hex, string Meaning)> DocumentedExact() =>
    [
        ("CCAABB01" + "80808080" + "8080808080808080" + "66" + "33", "MK DIY - all ports stop"),
        ("CCAABB01" + "6F808080" + "8080808080808080" + "55" + "33", "MK DIY - A -17"),
        ("CCAABB01" + "FF808080" + "8080808080808080" + "E5" + "33", "MK DIY - A +127"),
        ("CCAABB01" + "80738080" + "8080808080808080" + "59" + "33", "MK DIY - B -13"),
        ("CCAABB01" + "80800180" + "8080808080808080" + "E7" + "33", "MK DIY - C -127"),
        ("CCAABB01" + "808080FF" + "8080808080808080" + "E5" + "33", "MK DIY - D +127"),
        ("CCAABB01" + "80808001" + "8080808080808080" + "E7" + "33", "MK DIY - D -127"),
    ];

    [Fact]
    public void SpeedBytesAreShownRelativeToTheNeutralValue()
    {
        var tree = Write(Convert.FromHexString("CCAABB016F8080808080808080808080" + "55" + "33"));
        Assert.Equal("MK DIY - A -17", tree.Summary);
        var node = Flatten(tree.Roots).Single(n => n.Abbrev == "diy.speed.a");
        Assert.Equal(-17L, (long)node.Value.Number);
        Assert.Equal("stop", Flatten(tree.Roots).Single(n => n.Abbrev == "diy.speed.b").Display![..4]);
    }

    [Fact]
    public void WrongChecksumIsRecognisedButMarkedUncertain()
    {
        var frame = Convert.FromHexString("CCAABB016F8080808080808080808080" + "56" + "33"); // checksum off by one
        var tree = Write(frame);
        Assert.Equal("mkdiy", tree.Protocol);
        Assert.NotEqual(0, (int)(tree.Flags & NodeFlags.Warning));
        Assert.NotEqual(0, (int)(tree.Flags & NodeFlags.Inferred));
    }

    [Fact]
    public void WorkedChecksumExampleOfTheDocumentation()
    {
        // all stop: CC+AA+BB+01 = 0x232, plus 12 x 0x80 = 0x832, plus 0x34 = 0x866 -> 0x66
        Assert.Equal(0x66, DiyFrame.Checksum(Convert.FromHexString("CCAABB01808080808080808080808080" + "6633")));
        // A = 0xFF: the sum rises by 0x7F to 0x8B1, plus 0x34 = 0x8E5 -> 0xE5
        Assert.Equal(0xE5, DiyFrame.Checksum(Convert.FromHexString("CCAABB01FF8080808080808080808080" + "E533")));
    }

    [Fact]
    public void ShortValueWithTheHeaderIsShownRaw()
    {
        var tree = Write(Convert.FromHexString("CCAABB0180"));
        Assert.Equal("mkdiy", tree.Protocol);
        Assert.Contains("not an 18 byte frame", tree.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutDiscoveryNothingIsDecoded()
    {
        var tree = Write(Convert.FromHexString("CCAABB01808080808080808080808080" + "6633"), discovered: false);
        Assert.NotEqual("mkdiy", tree.Protocol);
    }

    private static IEnumerable<FieldNode> Flatten(IEnumerable<FieldNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
}
