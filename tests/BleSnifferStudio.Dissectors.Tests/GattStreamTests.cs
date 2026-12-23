// Tests of the per connection stream state of GATT value framing: several connections, reconnect with cached handles,
// the cap of streams per connection and mixed write types. Values are hand built ATT PDUs on a rig with the vendor modules.

using System.Text;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Dissectors.Tests;

/// <summary>
/// Stream state of the hub text protocol per connection and characteristic.
/// </summary>
public class GattStreamTests
{
    private const string AaOne = "50655A21";
    private const string AaTwo = "50655A22";
    private const string AaThree = "50655A23";

    private static AnalyzerRig NewRig() => new([new DissectorsModule()]);

    // Connection with a discovery that finds the write characteristic AE3B at value handle 0x000C and the notify characteristic AE3C at 0x000E.
    private static int[] Discover(AnalyzerRig rig, string aa, string advertiser, ref int evt)
    {
        rig.Connect(aa, advertiser);
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, [0x08, 0x01, 0x00, 0xFF, 0xFF, 0x03, 0x28], evt++, aa);
        rig.Att("S->M", sn, [0x09, 0x07, 0x0B, 0x00, 0x04, 0x0C, 0x00, 0x3B, 0xAE, 0x0D, 0x00, 0x10, 0x0E, 0x00, 0x3C, 0xAE], evt++, aa);
        return sn;
    }

    private static DissectedFrame WriteCmd(AnalyzerRig rig, int[] sn, string aa, string text, ref int evt, ushort handle = 0x000C, byte opcode = 0x52) =>
        rig.Service.Dissect(rig.Att("M->S", sn, [opcode, (byte)handle, (byte)(handle >> 8), .. Encoding.ASCII.GetBytes(text)], evt++, aa));

    [Fact]
    public void ConnectionsKeepSeparateStreams()
    {
        var rig = NewRig();
        int evt = 0, evtB = 0;
        var snA = Discover(rig, AaOne, "C0DE00000001", ref evt);
        var snB = Discover(rig, AaTwo, "C0DE00000002", ref evtB);
        var firstHalf = WriteCmd(rig, snA, AaOne, "T14407FFF0", ref evt);
        Assert.Contains("partial message (10 characters so far)", firstHalf.Summary, StringComparison.Ordinal);
        // an unrelated complete message on the other connection must not complete or disturb the partial one
        Assert.Contains("Handshake", WriteCmd(rig, snB, AaTwo, "T041AABBW", ref evtB).Summary, StringComparison.Ordinal);
        var rest = WriteCmd(rig, snA, AaOne, "00000000000000W", ref evt);
        Assert.Contains("Set speed", rest.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("uncertain", rest.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ReconnectUsesCachedHandlesAndSaysSo()
    {
        var rig = NewRig();
        int evt = 0;
        var sn = Discover(rig, AaOne, "C0DE00000001", ref evt);
        Assert.DoesNotContain("cached", WriteCmd(rig, sn, AaOne, "T041AABBW", ref evt).Summary, StringComparison.Ordinal);
        // same device, new connection, no discovery: the mapping comes from the cache
        rig.Connect(AaTwo, "C0DE00000001");
        var snTwo = new[] { 0, 0 };
        var evtTwo = 0;
        var tree = WriteCmd(rig, snTwo, AaTwo, "T041AABBW", ref evtTwo);
        Assert.Equal("mkh", tree.Protocol);
        Assert.EndsWith("(cached handle)", tree.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ReconnectStartsWithAnEmptyStream()
    {
        var rig = NewRig();
        int evt = 0;
        var sn = Discover(rig, AaOne, "C0DE00000001", ref evt);
        WriteCmd(rig, sn, AaOne, "T14407FFF0", ref evt); // partial message stays open on the first connection
        rig.Connect(AaTwo, "C0DE00000001");
        var evtTwo = 0;
        var tree = WriteCmd(rig, [0, 0], AaTwo, "T041AABBW", ref evtTwo);
        Assert.Contains("Handshake", tree.Summary, StringComparison.Ordinal); // not glued to the old partial text
        Assert.DoesNotContain("uncertain", tree.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void AtMostEightStreamsPerConnection()
    {
        var rig = NewRig();
        int evt = 0;
        rig.Connect(AaThree, "C0DE00000003");
        var sn = new[] { 0, 0 };
        // nine characteristics with the UUID of the write characteristic, three per response (value handles 0x12, 0x15, ... )
        ushort next = 1;
        for (var round = 0; round < 3; round++)
        {
            rig.Att("M->S", sn, [0x08, (byte)next, 0x00, 0xFF, 0xFF, 0x03, 0x28], evt++, AaThree);
            List<byte> response = [0x09, 0x07];
            for (var i = 0; i < 3; i++)
            {
                var declaration = (ushort)(0x10 + 3 * (round * 3 + i));
                response.AddRange([(byte)declaration, (byte)(declaration >> 8), 0x04, (byte)(declaration + 1), (byte)((declaration + 1) >> 8), 0x3B, 0xAE]);
                next = (ushort)(declaration + 1);
            }

            rig.Att("S->M", sn, [.. response], evt++, AaThree);
        }

        string Write(int index) => WriteCmd(rig, sn, AaThree, "T041AABBW", ref evt, (ushort)(0x11 + 3 * index)).Summary;
        for (var i = 0; i < 8; i++)
        {
            Assert.Contains("Handshake", Write(i), StringComparison.Ordinal);
        }

        Assert.Contains("not assembled", Write(8), StringComparison.Ordinal); // the ninth stream is refused
        Assert.Contains("Handshake", Write(3), StringComparison.Ordinal); // the existing ones keep working
    }

    [Fact]
    public void WriteRequestAndWriteCommandShareOneStream()
    {
        var rig = NewRig();
        int evt = 0;
        var sn = Discover(rig, AaOne, "C0DE00000001", ref evt);
        var first = WriteCmd(rig, sn, AaOne, "T14407FFF0", ref evt, opcode: 0x12); // Write Request
        Assert.Contains("partial message", first.Summary, StringComparison.Ordinal);
        rig.Att("S->M", sn, [0x13], evt++, AaOne); // Write Response
        var rest = WriteCmd(rig, sn, AaOne, "00000000000000W", ref evt, opcode: 0x52); // Write Command
        Assert.Contains("Set speed", rest.Summary, StringComparison.Ordinal);
    }
}
