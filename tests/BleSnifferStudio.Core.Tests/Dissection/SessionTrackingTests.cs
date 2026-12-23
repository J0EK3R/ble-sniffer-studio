// Tests of the session state of the analyzer: foreign CONNECT_INDs, stale ATT requests after missed packets, device name
// learning, address types, log rate limit and the small display fixes.

using BleSnifferStudio.TestSupport;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Connection table, GATT cache and request matching under packet loss and foreign traffic.
/// </summary>
public class SessionTrackingTests
{
    // Read By Type (characteristic declarations) answered with one characteristic: Device Name, declaration handle 2, value handle 3.
    private static readonly byte[] DiscoverRequest = [0x08, 0x01, 0x00, 0xFF, 0xFF, 0x03, 0x28];
    private static readonly byte[] DiscoverResponse = [0x09, 0x07, 0x02, 0x00, 0x02, 0x03, 0x00, 0x00, 0x2A];

    private static string Text(AnalyzerRig rig, Frame frame) => string.Join("|", LinkLayerTests.Walk(rig.Service.Dissect(frame).Roots).Select(n => n.Text));

    // A connection whose discovery found the Device Name characteristic (handle 3). Returns the SN counters for follow-up traffic.
    private static int[] Discovered(AnalyzerRig rig, string aa = "50655A21", string advertiser = "C0DE00000001")
    {
        rig.Connect(aa, advertiser);
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, DiscoverRequest, 1, aa);
        rig.Att("S->M", sn, DiscoverResponse, 2, aa);
        return sn;
    }

    // ------------------------------------------------------------ foreign connections

    [Fact]
    public void ForeignConnectIndsDoNotEvictTheFollowedConnectionOrItsGattMap()
    {
        var rig = new AnalyzerRig();
        var sn = Discovered(rig);
        byte[] pdu = [0x12, 0x0E, 0x00, .. new byte[40]];
        byte[] sdu = [.. BitConverter.GetBytes((ushort)pdu.Length), 4, 0, .. pdu];
        rig.Data("M->S", 2, sn[0], 0, sdu[..27], 3); // start of an SDU that is still open
        sn[0] ^= 1;
        var before = rig.Service.Connections().Single();

        for (var i = 0; i < 40; i++) // neighbours connect to other devices; the dongle does not follow them
        {
            rig.ConnectInd($"{0x61000000 + i:X8}", $"C0DE0000{i + 16:X2}00");
        }

        var last = rig.Data("M->S", 1, sn[0], 0, sdu[27..], 4);
        var after = Assert.Single(rig.Service.Connections()); // no foreign connection is listed
        Assert.Equal(before.Id, after.Id);
        Assert.Equal("following", after.State);
        Assert.Equal(before.Peer, after.Peer);
        Assert.Equal(FragmentKind.Last, last.Link!.Fragment!.Kind); // the open SDU survived
        Assert.NotEmpty(rig.Service.GattMap(after.Peer, 100)!.Entries);
        Assert.True(rig.Service.Stats().Peers <= 1);
    }

    [Fact]
    public void FollowedConnectionSurvivesTheConnectionTableLimitWhenOlderOnesAreOver()
    {
        var rig = new AnalyzerRig();
        for (var i = 0; i < LinkAnalyzer.MaxConnections + 4; i++)
        {
            rig.Connect($"{0x62000000 + i:X8}", $"C0DE000001{i:X2}");
            rig.Data("M->S", 1, 0, 0, [], 1, $"{0x62000000 + i:X8}");
        }

        var followed = rig.Service.Connections().Where(c => c.State == "following").ToList();
        Assert.Single(followed); // a new "I conn new" ends the one before: the firmware follows one connection
        Assert.Equal($"{0x62000000 + LinkAnalyzer.MaxConnections + 3:X8}", followed[0].AccessAddress);
        Assert.Equal(LinkAnalyzer.MaxConnections, rig.Service.Connections().Count);
    }

    [Fact]
    public void ConnectIndWithoutConnNewStartsNoConnectionButItsDataStillGetsTheAddresses()
    {
        var rig = new AnalyzerRig();
        rig.ConnectInd("50655A21", "C0DE00000001");
        Assert.Empty(rig.Service.Connections());
        rig.Data("M->S", 1, 0, 0, [], 1); // "I conn new" was lost on the way: the first data packet starts the connection
        var connection = Assert.Single(rig.Service.Connections());
        Assert.Equal("C0:DE:00:00:00:01", connection.Advertiser);
        Assert.Equal("following", connection.State);
    }

    [Fact]
    public void UpdateAndLostBelongToTheFollowedConnectionNotToAForeignConnectInd()
    {
        var rig = new AnalyzerRig();
        rig.Connect("50655A21", "C0DE00000001");
        rig.ConnectInd("60655A21", "C0DE00000009"); // a neighbour, seen after the followed connection started
        rig.Feed("I conn upd evt=6 int=40 lat=0 to=300 map=FFFFFFFF1F t=2000");
        rig.Feed("I conn lost reason=timeout evt=9 t=3000");
        var connection = Assert.Single(rig.Service.Connections());
        Assert.Equal("50655A21", connection.AccessAddress);
        Assert.Equal("lost", connection.State);
        Assert.Equal(50.0, connection.IntervalMs);
    }

    [Fact]
    public void PublicAndRandomAddressWithTheSameBytesHaveSeparateGattMaps()
    {
        var rig = new AnalyzerRig();
        rig.ConnectInd("50655A21", "C0DE00000001", 24, 0xE5); // random
        rig.Feed("I conn new aa=50655A21 crcinit=123456 int=24 lat=0 to=200 map=FFFFFFFF1F hop=7 chsel=2 sca=5 t=5000");
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, DiscoverRequest, 1);
        rig.Att("S->M", sn, DiscoverResponse, 2);
        rig.Feed("I conn lost reason=timeout evt=3 t=6000");
        rig.ConnectInd("50655A22", "C0DE00000001", 24, 0x25); // public, same six bytes
        rig.Feed("I conn new aa=50655A22 crcinit=123456 int=24 lat=0 to=200 map=FFFFFFFF1F hop=7 chsel=2 sca=5 t=7000");
        var notification = rig.Att("S->M", new[] { 0, 0 }, [0x1B, 0x03, 0x00, 1], 1, "50655A22");
        Assert.Null(notification.Link!.Att!.Attribute); // the other device's table is not used
        var peers = rig.Service.Connections().Select(c => c.Peer).Distinct().ToList();
        Assert.Equal(2, peers.Count);
        Assert.EndsWith("/random", peers.Single(p => p.EndsWith("/random")));
        Assert.NotNull(rig.Service.GattMap("C0:DE:00:00:00:01", 10)); // the plain address still finds a table
    }

    // ------------------------------------------------------------ stale requests

    [Fact]
    public void ResponseAfterMissedPacketsIsAnUncertainMatchAndNamesNothing()
    {
        var rig = new AnalyzerRig();
        var sn = Discovered(rig);
        var request = rig.Att("M->S", sn, [0x0A, 0x03, 0x00], 3); // Read Device Name
        // the response and the next request were missed; the answer to that other request arrives
        var response = rig.Att("S->M", sn, [0x0B, .. "Wrong Device"u8.ToArray()], 9);
        var att = response.Link!.Att!;
        Assert.True(att.MatchUncertain);
        Assert.Equal(request.Seq, att.RequestSeq);
        Assert.Null(att.Attribute); // no handle or UUID taken from the stale request
        Assert.Contains("match uncertain", Text(rig, response), StringComparison.OrdinalIgnoreCase);
        Assert.Null(rig.Service.GattMap(rig.Service.Connections().Single().Peer, 10)!.DeviceName);
    }

    [Fact]
    public void ResponseWithoutAnyLossStillMatchesAndLearnsTheDeviceName()
    {
        var rig = new AnalyzerRig();
        var sn = Discovered(rig);
        rig.Att("M->S", sn, [0x0A, 0x03, 0x00], 3);
        var response = rig.Att("S->M", sn, [0x0B, .. "Right Device"u8.ToArray()], 4);
        Assert.False(response.Link!.Att!.MatchUncertain);
        Assert.Equal(3, response.Link.Att.Attribute!.Handle);
        Assert.Equal("Right Device", rig.Service.GattMap(rig.Service.Connections().Single().Peer, 10)!.DeviceName);
    }

    [Fact]
    public void DiscoveryAnsweredAfterAGapLearnsNothing()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, DiscoverRequest, 1);
        rig.Att("S->M", sn, DiscoverResponse, 8); // events 2..7 without a captured packet
        Assert.Empty(rig.Service.GattMap(rig.Service.Connections().Single().Peer, 10)?.Entries ?? []);
    }

    [Fact]
    public void DeviceNameComesOnlyFromAPlainReadOfADiscoveredHandle()
    {
        var rig = new AnalyzerRig();
        var sn = Discovered(rig);
        rig.Att("M->S", sn, [0x0C, 0x03, 0x00, 0x05, 0x00], 3); // Read Blob at offset 5: the tail of the value, not the name
        rig.Att("S->M", sn, [0x0D, .. "tail"u8.ToArray()], 4);
        Assert.Null(rig.Service.GattMap(rig.Service.Connections().Single().Peer, 10)!.DeviceName);

        // a reconnect: the handle is only remembered ("cached"), a plain read of it must not set the name either
        rig.Feed("I conn lost reason=timeout evt=5 t=9000");
        rig.Connect("50655A22");
        var sn2 = new[] { 0, 0 };
        rig.Att("M->S", sn2, [0x0A, 0x03, 0x00], 1, "50655A22");
        rig.Att("S->M", sn2, [0x0B, .. "Cached Name"u8.ToArray()], 2, "50655A22");
        Assert.Null(rig.Service.GattMap(rig.Service.Connections().Last().Peer, 10)!.DeviceName);
    }

    // ------------------------------------------------------------ small fixes

    [Fact]
    public void WriteCommandOfTwoBytesIsNotTakenForANotificationSwitch()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var sn = new[] { 0, 0 };
        rig.Att("M->S", sn, [0x52, 0x0C, 0x00, 0x01, 0x00], 1); // Write Command with value 0001 to some characteristic
        Assert.Empty(rig.Service.GattMap(rig.Service.Connections().Single().Peer, 10)?.Entries ?? []);
        rig.Att("M->S", sn, [0x12, 0x0F, 0x00, 0x01, 0x00], 2); // a Write Request is the real notification switch
        Assert.NotEmpty(rig.Service.GattMap(rig.Service.Connections().Single().Peer, 10)!.Entries);
    }

    [Fact]
    public void ContinuationLongerThanTheAnnouncedSduBreaksItInsteadOfCuttingIt()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        byte[] sdu = [10, 0, 4, 0, .. new byte[8]]; // announces 10 bytes, 12 in the packet: 4 bytes of the start fragment ...
        rig.Data("M->S", 2, 0, 0, sdu[..8], 1); // header + 4 bytes
        var overrun = rig.Data("M->S", 1, 1, 0, new byte[20], 2); // ... but 20 more arrive where 10 are missing
        Assert.Equal(FragmentKind.Overrun, overrun.Link!.Fragment!.Kind);
        Assert.True(overrun.Link.Fragment.Sdu!.IsBroken);
        Assert.Contains("overrun", rig.Service.Dissect(overrun).Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LlControlOpcodeWithoutKnownLayoutIsNotCalledMalformed()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var frame = rig.Data("M->S", 3, 0, 0, [0x1A, 0x01, 0x02]); // LL_CTE_REQ: parameters are not decoded
        var tree = rig.Service.Dissect(frame);
        Assert.DoesNotContain(LinkLayerTests.Walk(tree.Roots), n => n.Flags.HasFlag(NodeFlags.Malformed));
        Assert.Contains("not decoded", string.Join("|", LinkLayerTests.Walk(tree.Roots).Select(n => n.Text)));
        var terminate = rig.Service.Dissect(rig.Data("M->S", 3, 1, 0, [0x02, 0x13, 0x99])); // known layout with a stray byte
        Assert.Contains(LinkLayerTests.Walk(terminate.Roots), n => n.Flags.HasFlag(NodeFlags.Malformed));
    }

    [Fact]
    public void AnalysisFailuresAreLoggedOncePerMinute()
    {
        var analyzer = new LinkAnalyzer(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var minute = System.Diagnostics.Stopwatch.Frequency * 60;
        Assert.True(analyzer.ShouldLogFailure(1000)); // the first one is logged
        for (var i = 1; i <= 1000; i++)
        {
            Assert.False(analyzer.ShouldLogFailure(1000 + i)); // a failure per frame is not
        }

        Assert.False(analyzer.ShouldLogFailure(1000 + minute - 1));
        Assert.True(analyzer.ShouldLogFailure(1000 + minute)); // one line per minute
    }
}
