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
/// <param name="Dongle">Id of the dongle that follows the connection (several dongles only).</param>
public sealed record ConnectionInfo(int Id, string AccessAddress, string? Initiator, string? Advertiser, string State, string? Reason,
    double? IntervalMs, int? Latency, double? TimeoutMs, int? Hop, int? ChSel, string? ChannelMap, string Encryption, bool PairingSeen,
    long Frames, long MissedEvents, long Retransmissions, int GattEntries, string Peer, long FirstSeq, long LastSeq, string? Dongle = null);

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
        /// <summary>
        /// SN of the last packet of this direction that was analysed (-1 = none yet).
        /// </summary>
        public int LastSn = -1;

        /// <summary>
        /// NESN of the last good packet of this direction: what this side expects from the other one next.
        /// </summary>
        public int LastNesn = -1;

        /// <summary>
        /// Connection event of the last good packet of this direction (-1 = none yet).
        /// </summary>
        public int LastEvt = -1;

        /// <summary>
        /// NESN of the first packet of the other direction that was heard after the last analysed packet of this direction:
        /// equals <see cref="LastSn"/> if the other side did not acknowledge it (-1 = no such packet heard yet).
        /// </summary>
        public int AckWitness = -1;

        /// <summary>
        /// True if a packet of this direction may have been lost since the last analysed one (missed event, gap, bad CRC).
        /// </summary>
        public bool ChainBroken;

        /// <summary>
        /// LLID and payload of the last analysed non-empty packet of this direction (to recognise a repeated packet).
        /// </summary>
        public byte[]? LastBody;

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

    /// <summary>
    /// Connection event of the last good packet of either direction (counts events without any packet).
    /// </summary>
    public int LastEvt { get; set; } = -1;

    /// <summary>
    /// Direction (0 or 1) of the last good packet, -1 if there was none.
    /// </summary>
    public int LastDir { get; set; } = -1;

    public Frame? FirstFrame { get; set; }

    public Frame? LastFrame { get; set; }

    /// <summary>
    /// Key of the peer's GATT cache.
    /// </summary>
    public string Peer { get; set; }

    public DirectionState[] Dir { get; } = [new(), new()];

    /// <summary>
    /// Framing state per characteristic value handle (bounded; see <see cref="MaxStreams"/>).
    /// </summary>
    public Dictionary<ushort, IStreamFramer> Streams { get; } = [];

    /// <summary>
    /// Streams tracked per connection.
    /// </summary>
    public const int MaxStreams = 8;

    public bool IsEncrypted => Encryption is 2 or 3;

    /// <summary>
    /// Marks every unfinished SDU as broken (packets were missed) and forgets it. Open ATT requests stay, but their
    /// matching with a later response is no longer certain.
    /// </summary>
    public void BreakPending()
    {
        foreach (var stream in Streams.Values)
        {
            stream.Reset(); // a gap: a half received message cannot be completed any more
        }

        foreach (var d in Dir)
        {
            d.Pending?.Break();
            d.Pending = null;
            if (d.OpenRequest is { Uncertain: false } open)
            {
                d.OpenRequest = open with { Uncertain = true };
            }
        }
    }

    public ConnectionInfo ToInfo(int gattEntries) => new(Id, AccessAddress.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
        Initiator, Advertiser, State, Reason, IntervalMs, Latency, TimeoutMs, Hop, ChSel, ChannelMap,
        Encryption switch { 1 => "requested", 2 => "encrypted", 3 => "probably-encrypted", _ => "none" }, PairingSeen, Frames, MissedEvents,
        Retransmissions, gattEntries, Peer, FirstFrame?.Seq ?? 0, LastFrame?.Seq ?? 0);
}
