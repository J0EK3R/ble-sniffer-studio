// Tests of the link layer dissection: CONNECT_IND (vector verified with the independent firmware parser), header bits and LL control.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Link layer dissector and connection tracking tests.
/// </summary>
public class LinkLayerTests
{
    // CONNECT_IND built by the firmware test helper; the firmware C parser printed
    // aa=50655a21 crc=abcdef int=24 lat=2 to=300 map=ffffffff1f hop=9 csa=1 sca=3 for exactly this PDU.
    private const string FirmwareConnectInd =
        "D6BE898E" + "2522a1a2a3a4a5a6665544332211215a6550efcdab030000180002002c01ffffffff1f69" + "ABCDEF";

    internal static IEnumerable<FieldNode> Walk(IEnumerable<FieldNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Walk(node.Children))
            {
                yield return child;
            }
        }
    }

    internal static FieldNode? Find(DissectedFrame tree, string abbrev) => Walk(tree.Roots).FirstOrDefault(n => n.Abbrev == abbrev);

    [Fact]
    public void ConnectIndMatchesTheFirmwareParser()
    {
        var rig = new AnalyzerRig();
        var frame = rig.Feed("B 1000 37 -50 1 01 0 " + FirmwareConnectInd)!;
        var tree = rig.Service.Dissect(frame);

        Assert.Equal(0x50655A21UL, Number(tree, "ll.conn.aa"));
        Assert.Equal(0xABCDEFUL, Number(tree, "ll.conn.crcinit"));
        Assert.Equal(24UL, Number(tree, "ll.conn.interval"));
        Assert.Equal(2UL, Number(tree, "ll.conn.latency"));
        Assert.Equal(300UL, Number(tree, "ll.conn.timeout"));
        Assert.Equal(9UL, Number(tree, "ll.conn.hop"));
        Assert.Equal(3UL, Number(tree, "ll.conn.sca"));
        Assert.Equal("FFFFFFFF1F", Convert.ToHexString(Find(tree, "ll.conn.chmap")!.Value.Bytes.Span));
        Assert.Equal(2UL, Number(tree, "ll.conn.chsel"));
        Assert.Empty(rig.Service.Connections()); // a CONNECT_IND alone may belong to a connection nobody follows
        rig.Feed("I conn new aa=50655A21 crcinit=ABCDEF int=24 lat=2 to=300 map=FFFFFFFF1F hop=9 chsel=2 sca=3 t=2000");
        var connection = Assert.Single(rig.Service.Connections());
        Assert.Equal("50655A21", connection.AccessAddress);
        Assert.Equal("A6:A5:A4:A3:A2:A1", connection.Initiator); // taken over from the CONNECT_IND frame
        Assert.Equal(30.0, connection.IntervalMs);
        Assert.Equal(9, connection.Hop);
        Assert.Equal(2, connection.Latency);
        Assert.Equal(3000.0, connection.TimeoutMs);
    }

    private static ulong Number(DissectedFrame tree, string abbrev)
    {
        var node = Find(tree, abbrev);
        Assert.NotNull(node);
        return node.Value.Number;
    }

    [Fact]
    public void LlControlTerminateIsNamedAndCarriesTheReason()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var frame = rig.Data("M->S", 3, 0, 0, [0x02, 0x13]);
        var tree = rig.Service.Dissect(frame);
        Assert.Contains("TERMINATE", tree.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Remote User Terminated", string.Join("|", Walk(tree.Roots).Select(n => n.Text)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EveryTreeKeepsItsRangesInsideTheBuffers()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        rig.Data("M->S", 3, 0, 0, [0x0C, 9, 0x57, 0, 0x34, 0x12]); // LL_VERSION_IND
        var frame = rig.Data("S->M", 1, 0, 1, []);
        var tree = rig.Service.Dissect(frame); // strict mode throws on a violation
        Assert.NotEmpty(tree.Roots);
    }
}
