// State of one followed connection, owned by the LinkAnalyzer (analyzer lock), and its read-only snapshot for display.

using BleSnifferStudio.Model;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Display snapshot of a connection (what the Connections page and the MCP tool show).
/// </summary>
/// <param name="Id">Connection id (1 and up, per session).</param>
/// <param name="AccessAddress">Access address, 8 hex digits.</param>
/// <param name="Initiator">Address of the central, if the CONNECT_IND was captured.</param>
/// <param name="Advertiser">Address of the peripheral, if the CONNECT_IND was captured.</param>
/// <param name="State">connecting, following, terminating, terminated or lost.</param>
/// <param name="Reason">Why the connection ended.</param>
/// <param name="IntervalMs">Connection interval in milliseconds.</param>
/// <param name="Latency">Peripheral latency in events.</param>
/// <param name="TimeoutMs">Supervision timeout in milliseconds.</param>
/// <param name="Hop">Hop increment (channel selection algorithm 1).</param>
/// <param name="ChSel">Channel selection algorithm (1 or 2) when known.</param>
/// <param name="ChannelMap">Channel map as 10 hex digits.</param>
/// <param name="Encryption">none, requested, encrypted or probably-encrypted.</param>
/// <param name="PairingSeen">True if SMP pairing traffic was seen.</param>
/// <param name="Frames">Good data packets analysed.</param>
/// <param name="MissedEvents">Connection events without any captured packet.</param>
/// <param name="Retransmissions">Packets that repeated the previous one.</param>
/// <param name="GattEntries">Attributes known for the peer device.</param>
/// <param name="Peer">Key of the peer's GATT map (for get_gatt_map).</param>
/// <param name="FirstSeq">Sequence number of the first frame of the connection (0 if unknown).</param>
/// <param name="LastSeq">Sequence number of the newest frame of the connection.</param>
public sealed record ConnectionInfo(int Id, string AccessAddress, string? Initiator, string? Advertiser, string State, string? Reason,
    double? IntervalMs, int? Latency, double? TimeoutMs, int? Hop, int? ChSel, string? ChannelMap, string Encryption, bool PairingSeen,
    long Frames, long MissedEvents, long Retransmissions, int GattEntries, string Peer, long FirstSeq, long LastSeq);

/// <summary>
/// Mutable state of one connection (analyzer thread, under the analyzer lock).
/// </summary>
internal sealed class Connection
{
    /// <summary>
    /// State of one direction of the connection (0 = master to slave, 1 = slave to master).
    /// </summary>
    public sealed class DirectionState
    {
        public int LastSn = -1;
        public SduAssembly? Pending;
        public AttRequest? OpenRequest;
        public int Implausible;
    }

    public Connection(int id, uint accessAddress)
    {
        Id = id;
        AccessAddress = accessAddress;
        Peer = "aa:" + accessAddress.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
    }

    public int Id { get; }

    public uint AccessAddress { get; }

    public string? Initiator { get; set; }

    public string? Advertiser { get; set; }

    public string State { get; set; } = "connecting";

    public string? Reason { get; set; }

    public double? IntervalMs { get; set; }

    public int? Latency { get; set; }

    public double? TimeoutMs { get; set; }

    public int? Hop { get; set; }

    public int? ChSel { get; set; }

    public string? ChannelMap { get; set; }

    /// <summary>
    /// 0 none, 1 requested (LL_ENC_REQ seen), 2 encrypted (LL_START_ENC_REQ seen), 3 probably encrypted.
    /// </summary>
    public int Encryption { get; set; }

    public bool PairingSeen { get; set; }

    public long Frames { get; set; }

    public long MissedEvents { get; set; }

    public long Retransmissions { get; set; }

    public int LastEvt { get; set; } = -1;

    public Frame? FirstFrame { get; set; }

    public Frame? LastFrame { get; set; }

    /// <summary>
    /// Key of the peer's GATT cache.
    /// </summary>
    public string Peer { get; set; }

    public DirectionState[] Dir { get; } = [new(), new()];

    public bool IsEncrypted => Encryption is 2 or 3;

    /// <summary>
    /// Marks every unfinished SDU as broken (packets were missed) and forgets it.
    /// </summary>
    public void BreakPending()
    {
        foreach (var d in Dir)
        {
            d.Pending?.Break();
            d.Pending = null;
        }
    }

    public ConnectionInfo ToInfo(int gattEntries) => new(Id, AccessAddress.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
        Initiator, Advertiser, State, Reason, IntervalMs, Latency, TimeoutMs, Hop, ChSel, ChannelMap,
        Encryption switch { 1 => "requested", 2 => "encrypted", 3 => "probably-encrypted", _ => "none" }, PairingSeen, Frames, MissedEvents,
        Retransmissions, gattEntries, Peer, FirstFrame?.Seq ?? 0, LastFrame?.Seq ?? 0);
}
