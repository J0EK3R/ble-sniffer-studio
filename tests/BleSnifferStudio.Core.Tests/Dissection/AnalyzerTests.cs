// Tests of the ingest analyzer: retransmissions, missed events, reassembly, GATT learning and encryption.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Connection tracking and GATT learning tests that replay hand-built packets.
/// </summary>
public class AnalyzerTests
{
    // ATT PDUs used by several tests.
    private static byte[] ReadByGroupTypeRequest() => [0x10, 0x01, 0x00, 0xFF, 0xFF, 0x00, 0x28];

    private static byte[] ServiceResponse() => [0x11, 0x06, 0x01, 0x00, 0x0B, 0x00, 0x0F, 0x18, 0x0C, 0x00, 0x10, 0x00, 0x34, 0x12];

    private static byte[] CharacteristicResponse() => [0x09, 0x07, 0x0D, 0x00, 0x12, 0x0E, 0x00, 0x3B, 0xAE];

    private static string Text(DissectedFrame tree) => string.Join("|", LinkLayerTests.Walk(tree.Roots).Select(n => n.Text));

    [Fact]
    public void RepeatedSequenceNumberIsARetransmission()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        // complete exchanges: the master's NESN shows that the slave's SN 1 was not acknowledged, so the slave repeats it
        rig.Data("M->S", 1, 0, 0, [], 1, "50655A21", 0x20);
        var first = rig.Data("S->M", 1, 0, 1, [], 1);
        rig.Data("M->S", 1, 1, 1, [], 2, "50655A21", 0x20);
        var second = rig.Data("S->M", 1, 1, 0, [], 2);
        rig.Data("M->S", 1, 0, 1, [], 3, "50655A21", 0x20);
        var repeat = rig.Data("S->M", 1, 1, 1, [], 3);
        Assert.False(first.Link!.Has(LinkFlags.Retransmission));
        Assert.False(second.Link!.Has(LinkFlags.Retransmission));
        Assert.True(repeat.Link!.Has(LinkFlags.Retransmission));
        Assert.Equal(1, rig.Service.Connections().Single().Retransmissions);
    }

    [Fact]
    public void RetransmissionDoesNotDuplicateReassemblyData()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        byte[] pdu = [0x12, 0x0E, 0x00, .. new byte[40]];
        byte[] sdu = [.. BitConverter.GetBytes((ushort)pdu.Length), 4, 0, .. pdu];
        rig.Data("M->S", 2, 0, 0, sdu[..27], 1, "50655A21", 0x20);
        rig.Data("S->M", 1, 0, 0, [], 1); // the slave did not acknowledge it (NESN still 0) ...
        rig.Data("M->S", 2, 0, 1, sdu[..27], 2, "50655A21", 0x20); // ... so the same SN again is a repetition
        rig.Data("S->M", 1, 0, 1, [], 2);
        var last = rig.Data("M->S", 1, 1, 1, sdu[27..], 3, "50655A21", 0x20);
        var tree = rig.Service.Dissect(last);
        Assert.Contains("Write Request", Text(tree));
        Assert.DoesNotContain(tree.Roots, n => n.Flags.HasFlag(NodeFlags.Malformed));
    }

    [Fact]
    public void MissedEventsAreCountedAndBreakPendingReassembly()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        byte[] pdu = [0x12, 0x0E, 0x00, .. new byte[40]];
        byte[] sdu = [.. BitConverter.GetBytes((ushort)pdu.Length), 4, 0, .. pdu];
        rig.Data("M->S", 2, 0, 0, sdu[..27], 10);
        var late = rig.Data("M->S", 1, 1, 0, sdu[27..], 14); // events 11..13 produced no packet
        Assert.Equal(3, late.Link!.MissedEvents);
        Assert.True(late.Link.Has(LinkFlags.Uncertain));
        Assert.Equal(3, rig.Service.Connections().Single().MissedEvents);
        Assert.NotEqual(FragmentKind.Last, late.Link.Fragment?.Kind);
    }

    [Fact]
    public void FragmentedSduIsReassembledForTheLastFragment()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sn = new[] { 0, 0 };
        byte[] pdu = [0x12, 0x0E, 0x00, .. Enumerable.Range(0, 60).Select(i => (byte)i)];
        var frames = rig.Sdu("M->S", sn, 4, pdu, 27, 1);
        Assert.Equal(3, frames.Count);
        Assert.Equal(FragmentKind.Start, frames[0].Link!.Fragment!.Kind);
        Assert.Equal(FragmentKind.Middle, frames[1].Link!.Fragment!.Kind);
        Assert.Equal(FragmentKind.Last, frames[2].Link!.Fragment!.Kind);
        var tree = rig.Service.Dissect(frames[2]);
        Assert.Contains("Write Request", tree.Summary);
        Assert.Equal(2, tree.Buffers.Count + 1);
        Assert.Contains("Reassembled", tree.Buffers[0].Name);
        var early = rig.Service.Dissect(frames[0]);
        Assert.Contains("reassembled in frame", Text(early), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OrphanContinuationAndOversizeSduAreFlaggedWithoutState()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var orphan = rig.Data("M->S", 1, 0, 0, [1, 2, 3], 1);
        Assert.Equal(FragmentKind.Orphan, orphan.Link!.Fragment!.Kind);
        var huge = rig.Data("M->S", 2, 1, 0, [0xFF, 0xFF, 4, 0, 1, 2], 2);
        Assert.Equal(FragmentKind.Oversize, huge.Link!.Fragment!.Kind);
        Assert.NotEmpty(rig.Service.Dissect(huge).Roots);
    }

    [Fact]
    public void ResponsesAreMatchedToTheirRequestAndLearnTheServices()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sn = new[] { 0, 0 };
        var request = rig.Att("M->S", sn, ReadByGroupTypeRequest(), 1);
        var response = rig.Att("S->M", sn, ServiceResponse(), 2);
        Assert.Equal(request.Seq, response.Link!.Att!.RequestSeq);
        Assert.Contains($"frame {request.Seq}", Text(rig.Service.Dissect(response)));

        var map = rig.Service.GattMap(rig.Service.Connections().Single().Peer, 100)!;
        Assert.Contains(map.Entries, e => e.Handle == 1 && e.Uuid!.Contains("180F", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(map.Entries, e => e.Handle == 0x0C && e.Uuid!.Contains("1234", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UnansweredAndUnmatchedResponsesAreVisible()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sn = new[] { 0, 0 };
        var lone = rig.Att("S->M", sn, ServiceResponse(), 1);
        Assert.True(lone.Link!.Att!.Unmatched);
        rig.Att("M->S", sn, ReadByGroupTypeRequest(), 2);
        var second = rig.Att("M->S", sn, ReadByGroupTypeRequest(), 3);
        Assert.True(second.Link!.Att!.PreviousUnanswered);
    }

    [Fact]
    public void CharacteristicsAreNamedByTheirHandlesAfterDiscovery()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, [0x08, 0x01, 0x00, 0xFF, 0xFF, 0x03, 0x28], 1);
        rig.Att("S->M", sn, CharacteristicResponse(), 2);
        var notification = rig.Att("S->M", sn, [0x1B, 0x0E, 0x00, 1, 2, 3], 3);
        Assert.Equal(AttrKind.CharacteristicValue, notification.Link!.Att!.Attribute!.Kind);
        Assert.Equal(AttrQuality.Discovered, notification.Link.Att.Attribute.Quality);
    }

    [Fact]
    public void ReconnectUsesTheCacheOfTheSameDeviceWithCachedQuality()
    {
        var rig = new AnalyzerRig();
        rig.Connect("50655A21", "C0DE00000001");
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, [0x08, 0x01, 0x00, 0xFF, 0xFF, 0x03, 0x28], 1);
        rig.Att("S->M", sn, CharacteristicResponse(), 2);
        rig.Feed("I conn lost reason=timeout evt=3 t=999999");
        rig.Connect("50655A22", "C0DE00000001");
        var notification = rig.Att("S->M", new[] { 0, 0 }, [0x1B, 0x0E, 0x00, 1], 1, "50655A22");
        Assert.Equal(AttrQuality.Cached, notification.Link!.Att!.Attribute!.Quality);
    }

    [Fact]
    public void SameHandleOfTwoDevicesDoesNotCollide()
    {
        var rig = new AnalyzerRig();
        rig.Connect("50655A21", "C0DE00000001");
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, [0x08, 0x01, 0x00, 0xFF, 0xFF, 0x03, 0x28], 1);
        rig.Att("S->M", sn, CharacteristicResponse(), 2);
        rig.Connect("60655A21", "C0DE00000002");
        var other = rig.Att("S->M", new[] { 0, 0 }, [0x1B, 0x0E, 0x00, 1], 1, "60655A21");
        Assert.Null(other.Link!.Att!.Attribute); // nothing known about the second device
    }

    [Fact]
    public void LeastRecentlyUsedPeersAreEvicted()
    {
        var rig = new AnalyzerRig();
        for (var i = 0; i < LinkAnalyzer.MaxPeers + 4; i++)
        {
            rig.Connect($"{0x51000000 + i:X8}", $"C0DE000000{i:X2}");
            rig.Feed("I conn lost reason=timeout evt=1 t=999999");
        }

        Assert.True(rig.Service.Stats().Peers <= LinkAnalyzer.MaxPeers);
        Assert.True(rig.Service.Connections().Count <= LinkAnalyzer.MaxConnections);
    }

    [Fact]
    public void StartEncryptionSwitchesBothDirectionsToEncryptedExceptEmptyPdus()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        rig.Data("S->M", 3, 0, 0, [0x05], 1); // LL_START_ENC_REQ (opcode 0x05 from the peripheral)
        var plain = rig.Data("M->S", 1, 0, 1, [], 2);
        var secret = rig.Data("M->S", 2, 1, 1, [1, 2, 3, 4, 5, 6, 7, 8, 9], 3);
        Assert.False(plain.Link!.Has(LinkFlags.Encrypted));
        Assert.True(secret.Link!.Has(LinkFlags.Encrypted));
        Assert.Contains("Encrypted", Text(rig.Service.Dissect(secret)));
        Assert.Equal("encrypted", rig.Service.Connections().Single().Encryption, true);
    }

    [Fact]
    public void BadCrcFramesDoNotChangeConnectionState()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        rig.Data("M->S", 2, 0, 0, [2, 0, 4, 0, 0x02, 0x17], 1);
        var bad = rig.Data("M->S", 2, 1, 0, [1, 2, 3], 2, "50655A21", 0, false);
        Assert.True(bad.Link!.Has(LinkFlags.BadCrc));
        Assert.Equal(1, rig.Service.Connections().Single().Frames);
    }

    [Fact]
    public void ConnectionLostEventEndsTheConnection()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        rig.Feed("I conn lost reason=terminate evt=5 t=999999");
        var info = rig.Service.Connections().Single();
        Assert.Equal("terminate", info.Reason);
        Assert.NotEqual("connected", info.State);
    }

    [Fact]
    public void ConnectionTableIsBounded()
    {
        var rig = new AnalyzerRig();
        for (var i = 0; i < 30; i++)
        {
            rig.Connect($"{0x52000000 + i:X8}", $"C0DE000001{i:X2}");
        }

        Assert.True(rig.Service.Connections().Count <= LinkAnalyzer.MaxConnections);
    }
}
