// Tests of the retransmission decision: a packet is only skipped as a repetition when SN, NESN and the event counter
// prove it; whenever packets may have been missed it is analysed and marked uncertain (never dropped silently).

using BleSnifferStudio.TestSupport;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Retransmission versus missed packets, both directions, with and without the gap flag.
/// </summary>
public class RetransmissionTests
{
    private const int Anchor = 0x20; // firmware flag: first packet of a connection event
    private const int Gap = 0x40; // firmware flag: a packet was probably missed before this one

    // An ATT PDU as one complete L2CAP SDU (LL payload of a start fragment).
    private static byte[] AttSdu(params byte[] pdu) => [.. BitConverter.GetBytes((ushort)pdu.Length), 4, 0, .. pdu];

    private static readonly byte[] Notification = AttSdu(0x1B, 0x0E, 0x00, 1, 2, 3);

    // One packet of the master (first of the event, anchor flag set).
    private static Frame Master(AnalyzerRig rig, int evt, int sn, int nesn, byte[]? payload = null, int flags = 0) =>
        rig.Data("M->S", payload is null ? 1 : 2, sn, nesn, payload ?? [], evt, "50655A21", Anchor | flags);

    // One packet of the slave (answer in the same event).
    private static Frame Slave(AnalyzerRig rig, int evt, int sn, int nesn, byte[]? payload = null, int flags = 0) =>
        rig.Data("S->M", payload is null ? 1 : 2, sn, nesn, payload ?? [], evt, "50655A21", flags);

    private static string Text(AnalyzerRig rig, Frame frame) => string.Join("|", LinkLayerTests.Walk(rig.Service.Dissect(frame).Roots).Select(n => n.Text));

    // Event 1 heard completely: master SN0/NESN0, slave SN0/NESN1.
    private static AnalyzerRig FirstEventHeard()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        Master(rig, 1, 0, 0);
        Slave(rig, 1, 0, 1);
        return rig;
    }

    [Fact]
    public void NewPacketAfterOneMissedSlavePacketIsAnalysedNotDropped()
    {
        var rig = FirstEventHeard();
        Master(rig, 2, 1, 1); // the slave's answer (SN 1) was not heard, the master accepted it
        Master(rig, 3, 0, 0);
        var fresh = Slave(rig, 3, 0, 1, Notification); // SN 0 again: equals the last heard SN, but it is new data
        Assert.False(fresh.Link!.Has(LinkFlags.Retransmission));
        Assert.True(fresh.Link.Has(LinkFlags.PossibleRetransmission));
        Assert.True(fresh.Link.Has(LinkFlags.Uncertain));
        Assert.Contains("Handle Value Notification", rig.Service.Dissect(fresh).Summary);
        Assert.Contains("possible retransmission", Text(rig, fresh), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, rig.Service.Connections().Single().Retransmissions);
    }

    [Fact]
    public void NewPacketAfterAMissedMasterPacketIsAnalysedNotDropped()
    {
        var rig = FirstEventHeard();
        Slave(rig, 2, 1, 0); // answer of event 2 heard, the master's packet (SN 1) was not
        var fresh = Master(rig, 3, 0, 0, AttSdu(0x0A, 0x03, 0x00));
        Assert.False(fresh.Link!.Has(LinkFlags.Retransmission));
        Assert.True(fresh.Link.Has(LinkFlags.PossibleRetransmission));
        Assert.Contains("Read Request", rig.Service.Dissect(fresh).Summary);
    }

    [Theory]
    [InlineData(1)] // odd number of missed events: the SN is the same again although the packet is new
    [InlineData(2)] // even: the SN differs
    [InlineData(3)]
    [InlineData(4)]
    public void WholeMissedEventsNeverTurnANewPacketIntoARetransmission(int missedEvents)
    {
        var rig = FirstEventHeard();
        var evt = 2 + missedEvents;
        var sn = (missedEvents + 1) % 2; // one toggle per event if everything is acknowledged
        var first = Master(rig, evt, sn, sn);
        var fresh = Slave(rig, evt, sn, sn ^ 1, Notification);
        Assert.False(fresh.Link!.Has(LinkFlags.Retransmission));
        Assert.Equal(missedEvents, first.Link!.MissedEvents); // counted on the first packet heard after the gap
        Assert.True(fresh.Link.Has(LinkFlags.Uncertain));
        Assert.Contains("Handle Value Notification", rig.Service.Dissect(fresh).Summary);
    }

    [Fact]
    public void RepeatAcrossMissedEventsIsNotProvableSoItIsAnalysedAndMarked()
    {
        var rig = FirstEventHeard();
        Master(rig, 2, 1, 0); // master did not get the slave's SN 0 ...
        Slave(rig, 2, 0, 0); // ... so the slave sends it again (heard, proven)
        Master(rig, 4, 0, 0); // event 3 not heard
        var again = Slave(rig, 4, 0, 1, Notification); // SN 0 once more: maybe a repeat, maybe new after the missed event
        Assert.False(again.Link!.Has(LinkFlags.Retransmission));
        Assert.True(again.Link.Has(LinkFlags.PossibleRetransmission));
    }

    [Fact]
    public void SameSnWithTheGapFlagIsNotProven()
    {
        var rig = FirstEventHeard();
        Master(rig, 2, 1, 0); // NACK of the slave's SN 0
        var again = Slave(rig, 2, 0, 0, Notification, Gap);
        Assert.False(again.Link!.Has(LinkFlags.Retransmission));
        Assert.True(again.Link.Has(LinkFlags.PossibleRetransmission));
        Assert.True(again.Link.Has(LinkFlags.Uncertain));
    }

    [Fact]
    public void SecondPacketOfTheSameDirectionInOneEventIsNotProven()
    {
        var rig = FirstEventHeard();
        Master(rig, 2, 1, 0);
        Slave(rig, 2, 0, 0, Notification);
        var twice = Slave(rig, 2, 0, 0, Notification); // the master's packet between them was not heard, no anchor flag
        Assert.False(twice.Link!.Has(LinkFlags.Retransmission));
        Assert.True(twice.Link.Has(LinkFlags.Uncertain));
    }

    [Fact]
    public void SlaveRetransmissionInTheNextEventIsProven()
    {
        var rig = FirstEventHeard();
        Master(rig, 2, 1, 0); // NACK: the master expects SN 0 again
        var repeat = Slave(rig, 2, 0, 0);
        Assert.True(repeat.Link!.Has(LinkFlags.Retransmission));
        Assert.False(repeat.Link.Has(LinkFlags.Uncertain));
        Assert.Equal(1, rig.Service.Connections().Single().Retransmissions);
    }

    [Fact]
    public void SlaveRetransmissionInTheSameEventIsProven()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        Master(rig, 5, 0, 0);
        Slave(rig, 5, 0, 1);
        rig.Data("M->S", 1, 1, 0, [], 5); // second exchange of the event: NACK
        var repeat = Slave(rig, 5, 0, 0);
        Assert.True(repeat.Link!.Has(LinkFlags.Retransmission));
    }

    [Fact]
    public void MasterRetransmissionIsProvenInTheNextEvent()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        Master(rig, 1, 0, 0);
        Slave(rig, 1, 0, 0); // the slave did not get the master's packet: NESN stays
        var repeat = Master(rig, 2, 0, 1);
        Assert.True(repeat.Link!.Has(LinkFlags.Retransmission));
        Assert.False(repeat.Link.Has(LinkFlags.Uncertain));
    }

    [Fact]
    public void AcknowledgedPacketSentAgainWithTheSameSnIsNewData()
    {
        var rig = FirstEventHeard();
        Master(rig, 2, 1, 1); // acknowledges the slave's SN 0 ...
        Slave(rig, 2, 1, 0); // ... slave sends SN 1 ...
        Master(rig, 3, 0, 0); // ... which was accepted too
        var fresh = Slave(rig, 3, 0, 1, Notification);
        Assert.False(fresh.Link!.Has(LinkFlags.Retransmission)); // the normal alternating case: SN differs from the last one
    }

    [Fact]
    public void ProvenRetransmissionFeedsNeitherReassemblyNorRequestMatching()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        byte[] sdu = AttSdu([0x12, 0x0E, 0x00, .. new byte[40]]);
        Master(rig, 1, 0, 0, sdu[..27]); // start fragment
        Slave(rig, 1, 0, 0); // not acknowledged
        var repeat = Master(rig, 2, 0, 1, sdu[..27]);
        Assert.True(repeat.Link!.Has(LinkFlags.Retransmission));
        Assert.Null(repeat.Link.Fragment); // not counted as a second start
        var last = rig.Data("M->S", 1, 1, 1, sdu[27..], 3, "50655A21", Anchor);
        Assert.Equal(FragmentKind.Last, last.Link!.Fragment!.Kind);
        Assert.Equal(2, last.Link.Fragment.Index); // exactly two fragments, the repeat is not one of them
        Assert.False(last.Link.Fragment.AbandonedPrevious);

        // a repeated request is not a second request
        var request = Master(rig, 4, 0, 0, AttSdu(0x0A, 0x03, 0x00));
        Slave(rig, 4, 1, 0);
        var request2 = Master(rig, 5, 0, 0, AttSdu(0x0A, 0x03, 0x00)); // NESN 0 acknowledges the slave's SN 1
        Assert.True(request2.Link!.Has(LinkFlags.Retransmission));
        Assert.Null(request2.Link.Att);
        var response = Slave(rig, 5, 0, 1, AttSdu(0x0B, 0x41));
        Assert.Equal(request.Seq, response.Link!.Att!.RequestSeq);
        Assert.False(response.Link.Att.Unmatched);
    }

    // ------------------------------------------------------------ repeated fragments (acknowledgement lost)

    // A Write Request / Notification of 104 ATT bytes: an SDU of 108 bytes in four fragments of 27 bytes.
    private static byte[] BigSdu(byte opcode) => AttSdu([opcode, 0x0E, 0x00, .. Enumerable.Range(1, 101).Select(i => (byte)i)]);

    [Fact]
    public void MasterFragmentRepeatedAfterALostAcknowledgementIsNotAppended()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sdu = BigSdu(0x12);
        rig.Data("M->S", 2, 0, 0, sdu[..27], 1, "50655A21", Anchor);
        Slave(rig, 1, 0, 1);
        rig.Data("M->S", 1, 1, 1, sdu[27..54], 2, "50655A21", Anchor);
        Slave(rig, 2, 1, 0); // acknowledged ...
        var repeat = rig.Data("M->S", 1, 1, 0, sdu[27..54], 3, "50655A21", Anchor); // ... but the master did not hear it (NESN and MD may differ)
        Slave(rig, 3, 0, 0);
        rig.Data("M->S", 1, 0, 0, sdu[54..81], 4, "50655A21", Anchor);
        Slave(rig, 4, 1, 1);
        var last = rig.Data("M->S", 1, 1, 1, sdu[81..], 5, "50655A21", Anchor);

        Assert.True(repeat.Link!.Has(LinkFlags.LikelyRetransmission));
        Assert.Null(repeat.Link.Fragment); // not a fragment of the SDU
        Assert.Contains("Likely retransmission", rig.Service.Dissect(repeat).Summary);
        Assert.Equal(FragmentKind.Last, last.Link!.Fragment!.Kind);
        Assert.Equal(4, last.Link.Fragment.Index);
        Assert.False(last.Link.Fragment.Sdu!.IsUncertain);
        Assert.Equal(sdu, last.Link.Fragment.Sdu.Bytes); // the right 108 bytes
        Assert.Contains("Write Request", rig.Service.Dissect(last).Summary);
        Assert.DoesNotContain("not certain", rig.Service.Dissect(last).Summary);
    }

    [Fact]
    public void SlaveFragmentRepeatedAfterALostAcknowledgementIsNotAppended()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sdu = BigSdu(0x1B);
        Master(rig, 1, 0, 0);
        rig.Data("S->M", 2, 0, 1, sdu[..27], 1);
        Master(rig, 2, 1, 1);
        rig.Data("S->M", 1, 1, 0, sdu[27..54], 2);
        Master(rig, 3, 0, 0); // the master acknowledged ... (NESN 0) ...
        var repeat = rig.Data("S->M", 1, 1, 1, sdu[27..54], 3); // ... the slave did not hear it and sends the fragment again
        Master(rig, 4, 1, 0);
        rig.Data("S->M", 1, 0, 0, sdu[54..81], 4);
        Master(rig, 5, 0, 1);
        var last = rig.Data("S->M", 1, 1, 1, sdu[81..], 5);

        Assert.True(repeat.Link!.Has(LinkFlags.LikelyRetransmission));
        Assert.Equal(FragmentKind.Last, last.Link!.Fragment!.Kind);
        Assert.Equal(sdu, last.Link.Fragment.Sdu!.Bytes);
        Assert.False(last.Link.Fragment.Sdu.IsUncertain);
        Assert.Contains("Handle Value Notification", rig.Service.Dissect(last).Summary);
    }

    [Fact]
    public void IdenticalPayloadWithADifferentSnIsNewData()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        byte[] sdu = AttSdu([0x12, 0x0E, 0x00, .. new byte[74]]); // 81 bytes: fragments 2 and 3 are all zeros
        rig.Data("M->S", 2, 0, 0, sdu[..27], 1, "50655A21", Anchor);
        rig.Data("M->S", 1, 1, 0, sdu[27..54], 2, "50655A21", Anchor);
        var last = rig.Data("M->S", 1, 0, 0, sdu[54..], 3, "50655A21", Anchor); // same bytes as before, SN toggled
        Assert.False(last.Link!.Has(LinkFlags.LikelyRetransmission));
        Assert.Equal(FragmentKind.Last, last.Link.Fragment!.Kind);
        Assert.Equal(3, last.Link.Fragment.Index);
        Assert.False(last.Link.Fragment.Sdu!.IsUncertain);
        Assert.Contains("Write Request", rig.Service.Dissect(last).Summary);
    }

    [Fact]
    public void UncertainFragmentWithADifferentPayloadMakesTheWholeSduUncertainAndTeachesNothing()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, [0x08, 0x01, 0x00, 0xFF, 0xFF, 0x03, 0x28], 1);
        // five characteristic declarations (handle, properties, value handle, UUID 2A00) in a 41 byte SDU: 27 + 7 + 7 bytes
        byte[] entries = [.. Enumerable.Range(0, 5).SelectMany(i => new byte[] { (byte)(2 + 3 * i), 0, 0x02, (byte)(3 + 3 * i), 0, 0x00, 0x2A })];
        byte[] sdu = AttSdu([0x09, 0x07, .. entries]);
        rig.Data("S->M", 2, 0, 0, sdu[..27], 2);
        rig.Data("S->M", 1, 1, 0, sdu[27..34], 3);
        var last = rig.Data("S->M", 1, 1, 0, sdu[34..], 4); // SN 1 again but different bytes: appended, cannot be vouched for
        Assert.True(last.Link!.Has(LinkFlags.PossibleRetransmission));
        Assert.Equal(FragmentKind.Last, last.Link.Fragment!.Kind);
        Assert.True(last.Link.Fragment.Sdu!.IsUncertain);
        Assert.True(last.Link.Has(LinkFlags.Uncertain));
        Assert.True(last.Link.Att!.MatchUncertain);
        var tree = rig.Service.Dissect(last);
        Assert.Contains("(content not certain)", tree.Summary);
        Assert.Contains("not certain", string.Join("|", LinkLayerTests.Walk(tree.Roots).Select(n => n.Text)));
        Assert.Empty(rig.Service.GattMap(rig.Service.Connections().Single().Peer, 100)?.Entries ?? []); // nothing learned
    }
}
