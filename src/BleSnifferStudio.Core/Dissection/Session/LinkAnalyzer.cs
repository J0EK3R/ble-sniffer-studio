// Ingest-time analysis of the frame stream: the part of dissection that needs order and memory.
//
// Called on the reader thread for every frame, in stream order, before the frame becomes visible to anybody
// (and outside the engine's data lock). It tracks connections (from the "I conn" events and data packets; a CONNECT_IND
// frame is only remembered until the firmware reports that it follows that connection), decides retransmission by SN
// and NESN, collects L2CAP fragments, matches ATT requests with responses and learns the GATT database from discovery
// responses. The result is an immutable LinkAnnotation stored on the frame.
//
// Principle: data is never dropped silently. A packet is only treated as a retransmission (and skipped) when SN, NESN
// and the event counter prove it; whenever packets may have been missed it is analysed and marked uncertain.
//
// Cost is O(frame length), without I/O and without waiting. All state sits behind one short lock (_lock) that is only
// shared with Snapshot readers (UI / MCP, a few calls per second); an exception inside the analysis marks the frame
// and resets the state of its connection but never reaches the caller.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Counters of the analyzer.
/// </summary>
/// <param name="Connections">Connections currently tracked.</param>
/// <param name="Errors">Frames whose analysis failed.</param>
/// <param name="Peers">Devices with a GATT map.</param>
public sealed record AnalyzerStats(int Connections, long Errors, int Peers);

/// <summary>
/// Stateful part of the dissection.
/// </summary>
public sealed class LinkAnalyzer(ILogger log, Func<int>? nextId = null)
{
    /// <summary>
    /// Connections tracked at the same time (the least recently created one is dropped).
    /// </summary>
    public const int MaxConnections = 8;

    /// <summary>
    /// Devices whose GATT map is kept.
    /// </summary>
    public const int MaxPeers = 16;

    /// <summary>
    /// Largest L2CAP SDU (header included) that is reassembled.
    /// </summary>
    public const int MaxSdu = 1024;

    private const int ImplausibleLimit = 3;
    private const int CacheLimit = 2048;
    private const int MaxPending = 8; // CONNECT_IND frames remembered until the firmware reports which one it follows
    private static readonly long FailureLogInterval = Stopwatch.Frequency * 60; // analysis failures are logged once a minute

    private readonly object _lock = new();
    private IReadOnlyList<IValueFramer> _framers = [];

    /// <summary>
    /// Sets the framers that assemble messages from characteristic values (call before the first frame).
    /// </summary>
    public void SetFramers(IReadOnlyList<IValueFramer> framers) => _framers = framers;

    /// <summary>
    /// The analyzer lock (test hook: lets a test prove that no other component waits on it).
    /// </summary>
    internal object Gate => _lock;
    private readonly Dictionary<uint, Connection> _byAa = [];
    private readonly Dictionary<string, GattCache> _peers = [];
    private readonly Dictionary<(int, LinkFlags), LinkAnnotation> _shared = [];
    private readonly Dictionary<uint, ConnectInd> _pending = [];
    private Connection? _current; // the connection the dongle follows (the firmware follows one at a time)
    private int _nextId = 1;

    /// <summary>
    /// Id of the dongle whose stream this analyzer sees; written into the connection list (null with a single dongle).
    /// </summary>
    public string? DongleId { get; set; }
    private long _use;
    private long _errors;
    private long _lastFailureLog; // Stopwatch timestamp of the last logged failure (0 = none yet)
    private long _suppressedFailures;

    /// <summary>
    /// What a CONNECT_IND frame announced (kept until the matching "I conn new" or the first data packet).
    /// </summary>
    private sealed record ConnectInd(uint AccessAddress, string Initiator, string Advertiser, string PeerKey, double IntervalMs, int Latency,
        double TimeoutMs, string ChannelMap, int Hop, int ChSel, long Order);

    /// <summary>
    /// Counters for the status.
    /// </summary>
    public AnalyzerStats Stats()
    {
        lock (_lock)
        {
            return new AnalyzerStats(_byAa.Count, _errors, _peers.Count);
        }
    }

    /// <summary>
    /// Analyses one frame and stores the result in <see cref="Frame.Link"/>. Never throws.
    /// </summary>
    public void Analyze(Frame frame)
    {
        try
        {
            lock (_lock)
            {
                frame.Link = frame.Kind switch
                {
                    FrameKinds.Conn => OnConnEvent(frame),
                    FrameKinds.Ble => OnBle(frame),
                    _ => null,
                };
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            long suppressed;
            bool report;
            lock (_lock)
            {
                _errors++;
                _current?.BreakPending();
                report = ShouldLogFailure(Stopwatch.GetTimestamp());
                suppressed = _suppressedFailures;
                _suppressedFailures = report ? 0 : _suppressedFailures;
            }

            // A persistent bug fails on every frame: log the first failure and then one line per minute, not one per frame.
            if (report)
            {
                log.LogError(ex, "analysing frame failed; the frame is shown without connection details ({Suppressed} similar failures not logged)", suppressed);
            }

            frame.Link = LinkAnnotation.Failed;
        }
    }

    /// <summary>
    /// Rate limit of the failure log: true for the first failure and then at most once per minute (analyzer lock held).
    /// </summary>
    internal bool ShouldLogFailure(long nowTicks)
    {
        if (_lastFailureLog != 0 && nowTicks - _lastFailureLog < FailureLogInterval)
        {
            _suppressedFailures++;
            return false;
        }

        _lastFailureLog = nowTicks == 0 ? 1 : nowTicks;
        return true;
    }

    /// <summary>
    /// Connections that are tracked, newest first.
    /// </summary>
    public IReadOnlyList<ConnectionInfo> Connections()
    {
        lock (_lock)
        {
            return [.. _byAa.Values.OrderByDescending(c => c.Id).Select(c => c.ToInfo(_peers.GetValueOrDefault(c.Peer)?.Count ?? 0) with { Dongle = DongleId })];
        }
    }

    /// <summary>
    /// The GATT map of a device. <paramref name="key"/> is a peer key, an address or an access address (8 hex digits).
    /// </summary>
    public GattMapSnapshot? GattMap(string key, int limit)
    {
        lock (_lock)
        {
            var wanted = key.Trim();
            var connection = _byAa.Values.OrderByDescending(c => c.Id).FirstOrDefault(c =>
                string.Equals(c.AccessAddress.ToString("X8", CultureInfo.InvariantCulture), wanted, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Advertiser, wanted, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Peer, wanted, StringComparison.OrdinalIgnoreCase));
            var peerKey = connection?.Peer ?? wanted;

            // A plain address (without the "/public" or "/random" suffix of the peer key) finds the most recently used device.
            var peer = _peers.Values.Where(p => string.Equals(p.Key, peerKey, StringComparison.OrdinalIgnoreCase)
                    || p.Key.StartsWith(peerKey + "/", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => p.LastUsed).FirstOrDefault();
            return peer?.Snapshot(connection?.Id ?? 0, limit);
        }
    }

    // ------------------------------------------------------------ connection events

    // "I conn new|upd|lost|drop": keeps the connection table and returns the annotation of the event frame.
    private LinkAnnotation? OnConnEvent(Frame frame)
    {
        var info = frame.Info;
        if (info is null)
        {
            return null;
        }

        switch (info.Str("ev"))
        {
            case "new":
                var aa = info.Str("aa") is { } text && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0u;
                var connection = CreateConnection(aa, frame);
                ApplyParameters(connection, info);
                break;
            // "upd" and "lost" carry no access address: the firmware follows one connection at a time, so they belong to _current.
            case "upd":
                if (_current is not null)
                {
                    ApplyParameters(_current, info);
                }

                break;
            case "lost":
                if (_current is not null)
                {
                    _current.State = info.Str("reason") == "terminate" ? "terminated" : "lost";
                    _current.Reason = info.Str("reason");
                    _current.BreakPending();
                }

                break;
            case "drop":
                _current?.BreakPending(); // the dongle dropped reports: fragments may be missing
                break;
        }

        var id = _current?.Id ?? 0;
        if (info.Str("ev") == "lost")
        {
            _current = null;
        }

        return id == 0 ? null : Shared(id, LinkFlags.None);
    }

    private static void ApplyParameters(Connection c, FieldBag info)
    {
        c.IntervalMs = info.TryGetValue("int_ms", out var i) ? Convert.ToDouble(i, CultureInfo.InvariantCulture) : c.IntervalMs;
        c.TimeoutMs = info.TryGetValue("to_ms", out var t) ? Convert.ToDouble(t, CultureInfo.InvariantCulture) : c.TimeoutMs;
        c.Latency = info.Int("lat") ?? c.Latency;
        c.Hop = info.Int("hop") ?? c.Hop;
        c.ChSel = info.Int("chsel") ?? c.ChSel;
        c.ChannelMap = info.Str("map") ?? c.ChannelMap;
    }

    // Creates the connection the dongle follows (from "I conn new" or, without that line, from its first data packet).
    // Details of a CONNECT_IND seen before are taken over. An older connection with the same access address is replaced;
    // a connection that was still being followed is over now, because the firmware follows one connection at a time.
    private Connection CreateConnection(uint aa, Frame frame)
    {
        _byAa.Remove(aa);
        if (_current is { State: "following" } previous)
        {
            previous.State = "lost";
            previous.BreakPending();
        }

        if (_byAa.Count >= MaxConnections)
        {
            EvictConnection();
        }

        var connection = new Connection(nextId?.Invoke() ?? _nextId++, aa) { FirstFrame = frame, State = "following" };
        if (_pending.Remove(aa, out var announced))
        {
            connection.Initiator = announced.Initiator;
            connection.Advertiser = announced.Advertiser;
            connection.Peer = announced.PeerKey;
            connection.IntervalMs = announced.IntervalMs;
            connection.Latency = announced.Latency;
            connection.TimeoutMs = announced.TimeoutMs;
            connection.ChannelMap = announced.ChannelMap;
            connection.Hop = announced.Hop;
            connection.ChSel = announced.ChSel;
        }

        _byAa[aa] = connection;
        _current = connection;
        return connection;
    }

    // Drops the oldest connection that is not being followed (only if all of them are followed, the oldest of them).
    private void EvictConnection()
    {
        var candidates = _byAa.Values.Where(c => c.State != "following").ToList();
        var victim = (candidates.Count > 0 ? candidates : [.. _byAa.Values]).OrderBy(c => c.Id).First();
        _byAa.Remove(victim.AccessAddress);
    }

    // ------------------------------------------------------------ BLE packets

    private LinkAnnotation? OnBle(Frame frame)
    {
        if (frame.Data.Length < BleAdvParser.AaLen + BleAdvParser.HeaderLen + BleAdvParser.CrcLen)
        {
            return null;
        }

        var aa = BinaryPrimitives.ReadUInt32LittleEndian(frame.Data);
        if ((frame.Flags & LineProtocol.FlagData) != 0)
        {
            return OnData(frame, aa);
        }

        return aa == BlePhdr.AdvAccessAddress && frame.CrcOk == true ? OnAdvertising(frame) : null;
    }

    // Reads a CONNECT_IND and remembers it. It creates no connection: the frame may belong to a neighbour's connection
    // that is not followed. The connection starts with the firmware's "I conn new" line (or the first data packet).
    private LinkAnnotation? OnAdvertising(Frame frame)
    {
        var pdu = frame.Pdu;
        if ((pdu[0] & 0x0F) != 0x05 || pdu.Length != 2 + 34 || pdu[1] != 34)
        {
            return null;
        }

        var p = pdu.AsSpan(2);
        var aa = BinaryPrimitives.ReadUInt32LittleEndian(p[12..]);
        var advertiser = BleAdvParser.FormatAddress(p.Slice(6, 6));
        if (_pending.Count >= MaxPending && !_pending.ContainsKey(aa))
        {
            _pending.Remove(_pending.Values.OrderBy(c => c.Order).First().AccessAddress);
        }

        // The address type bits (TxAdd = initiator, RxAdd = advertiser) belong to the identity of the peer: a public and
        // a random address with the same bytes are two devices.
        _pending[aa] = new ConnectInd(aa, BleAdvParser.FormatAddress(p[..6]), advertiser, PeerKey(advertiser, (pdu[0] & 0x80) != 0),
            BinaryPrimitives.ReadUInt16LittleEndian(p[22..]) * 1.25, BinaryPrimitives.ReadUInt16LittleEndian(p[24..]),
            BinaryPrimitives.ReadUInt16LittleEndian(p[26..]) * 10.0, Convert.ToHexString(p.Slice(28, 4)) + (p[32] & 0x1F).ToString("X2", CultureInfo.InvariantCulture),
            p[33] & 0x1F, (pdu[0] & 0x20) != 0 ? 2 : 1, ++_use);
        return null;
    }

    private static string PeerKey(string address, bool random) => address + (random ? "/random" : "/public");

    // ------------------------------------------------------------ data channel packets

    private LinkAnnotation? OnData(Frame frame, uint aa)
    {
        if (!_byAa.TryGetValue(aa, out var c))
        {
            if (frame.CrcOk != true)
            {
                return Shared(0, LinkFlags.BadCrc); // a damaged packet must not start a connection with a garbage access address
            }

            c = CreateConnection(aa, frame); // capture without the "I conn new" line: implicit connection
        }

        c.FirstFrame ??= frame; // sequence numbers are assigned after the analysis; the frames are read later
        c.LastFrame = frame;
        c.State = c.State == "connecting" ? "following" : c.State;
        var dir = (frame.Flags & LineProtocol.FlagDirS2M) != 0 ? 1 : 0;
        var flags = LinkFlags.None;
        if (frame.CrcOk != true)
        {
            c.Dir[dir].ChainBroken = true; // a packet of this direction was on the air but gave no state: its SN is unknown
            return Shared(c.Id, LinkFlags.BadCrc); // a packet with a wrong CRC feeds no state
        }

        var pdu = frame.Pdu;
        if (pdu.Length < 2 || pdu[1] != pdu.Length - 2)
        {
            return Shared(c.Id, LinkFlags.BadLength);
        }

        var header = pdu[0];
        var llid = header & 0x03;
        var sn = (header >> 3) & 1;
        var nesn = (header >> 2) & 1;
        var evt = frame.Decoded.Int("evt") ?? -1;
        c.Frames++;
        var twice = SameDirectionTwice(c, dir, evt, frame); // needs the event of the previous packet: ask before MissedEvents moves it
        var missed = MissedEvents(c, evt);
        var anomaly = missed > 0 || twice || (frame.Flags & LineProtocol.FlagGap) != 0;
        var state = c.Dir[dir];
        if (anomaly)
        {
            c.BreakPending();
            c.Dir[0].ChainBroken = c.Dir[1].ChainBroken = true; // packets of either direction may be missing
        }

        if (anomaly || state.ChainBroken)
        {
            flags |= LinkFlags.Uncertain;
        }

        if (state.LastSn == sn)
        {
            if (IsProvenRetransmission(c, dir, sn, evt, anomaly))
            {
                c.Retransmissions++;
                Remember(c, dir, nesn, evt, false, sn);
                return Annotation(c.Id, flags | LinkFlags.Retransmission, missed, null, null);
            }

            // Same SN and the very same bytes right after the previous packet, nothing missed: the other side's
            // acknowledgement was lost. Appending it to a reassembly would corrupt the SDU, so it is not analysed.
            if (IsIdenticalRepeat(state, llid, pdu, evt, anomaly))
            {
                c.Retransmissions++;
                Remember(c, dir, nesn, evt, false, sn);
                return Annotation(c.Id, flags | LinkFlags.LikelyRetransmission, missed, null, null);
            }

            // Same SN, but a missed packet could have made it a new one: analyse it and say so.
            flags |= LinkFlags.Uncertain | LinkFlags.PossibleRetransmission;
        }

        state.LastBody = pdu.Length > 2 ? [(byte)llid, .. pdu.AsSpan(2)] : null;

        Remember(c, dir, nesn, evt, true, sn);
        var payload = pdu.AsSpan(2);
        if ((header & 0x20) != 0 && payload.Length > 0)
        {
            payload = payload[1..]; // CTEInfo byte of packets with the CP bit
        }

        return llid switch
        {
            3 => OnControl(c, payload, flags, missed),
            1 or 2 => OnL2cap(c, dir, frame, llid, payload, flags, missed),
            _ => Annotation(c.Id, flags, missed, null, null),
        };
    }

    // Two packets of the same direction in one connection event without the anchor flag: the answer of the other side was
    // missed (or the event number is wrong), so the sequence of SNs cannot be trusted.
    private static bool SameDirectionTwice(Connection c, int dir, int evt, Frame frame) =>
        evt >= 0 && c.LastDir == dir && c.LastEvt == evt && (frame.Flags & LineProtocol.FlagAnchor) == 0;

    // A packet with the SN of the previous packet of its direction is a proven repetition only if
    //  - no packet can have been missed (no gap, no skipped event, the previous packet of this direction was in the same
    //    or the previous connection event),
    //  - the other side has been heard since, recently, and its NESN never acknowledged the previous packet (SN == NESN
    //    means "send this one again"). Without that witness a missed new packet with the same SN is just as likely.
    private static bool IsProvenRetransmission(Connection c, int dir, int sn, int evt, bool anomaly)
    {
        var own = c.Dir[dir];
        var other = c.Dir[1 - dir];
        return !anomaly && !own.ChainBroken && evt >= 0 && Distance(own.LastEvt, evt) <= 1 && Distance(other.LastEvt, evt) <= 1
            && own.AckWitness == sn && other.LastNesn == sn;
    }

    // The packet has the SN, the LLID and the payload of the previous non-empty packet of its direction, in the same or the
    // next event, and nothing was missed (NESN and MD may differ in a real repeat, so they are not compared).
    private static bool IsIdenticalRepeat(Connection.DirectionState own, int llid, byte[] pdu, int evt, bool anomaly) =>
        !anomaly && !own.ChainBroken && evt >= 0 && Distance(own.LastEvt, evt) <= 1 && own.LastBody is { } last
        && last.Length == pdu.Length - 1 && last[0] == llid && last.AsSpan(1).SequenceEqual(pdu.AsSpan(2));

    // Events from <paramref name="from"/> to <paramref name="to"/> (16 bit counter, wraps); a large value if unknown or backwards.
    private static int Distance(int from, int to) => from < 0 ? int.MaxValue : (to - from) & 0xFFFF;

    // Records what a good packet told: its NESN is the acknowledgement of the other direction's last packet; a packet that
    // was analysed as new becomes the reference for the next SN comparison of its direction.
    private static void Remember(Connection c, int dir, int nesn, int evt, bool accepted, int sn)
    {
        var own = c.Dir[dir];
        var other = c.Dir[1 - dir];
        if (other.AckWitness < 0)
        {
            other.AckWitness = nesn;
        }

        own.LastNesn = nesn;
        own.LastEvt = evt;
        c.LastDir = dir;
        if (accepted)
        {
            own.LastSn = sn;
            own.AckWitness = -1; // the next packet of the other side will tell whether this one was acknowledged
            own.ChainBroken = false;
        }
    }

    // Connection events skipped between the previous packet and this one (event counter is 16 bit and wraps).
    private static int MissedEvents(Connection c, int evt)
    {
        var missed = 0;
        if (evt >= 0 && c.LastEvt >= 0)
        {
            var diff = (evt - c.LastEvt) & 0xFFFF;
            missed = diff is >= 2 and < 0x8000 ? diff - 1 : 0;
        }

        c.LastEvt = evt >= 0 ? evt : c.LastEvt;
        c.MissedEvents += missed;
        return missed;
    }

    // LL control PDUs: follow termination and the start of encryption.
    private LinkAnnotation OnControl(Connection c, ReadOnlySpan<byte> payload, LinkFlags flags, int missed)
    {
        if (payload.Length == 0)
        {
            return Annotation(c.Id, flags, missed, null, null);
        }

        if (c.IsEncrypted)
        {
            return Annotation(c.Id, flags | EncryptionFlag(c), missed, null, null); // opcode is encrypted too
        }

        switch (payload[0])
        {
            case 0x02: // LL_TERMINATE_IND
                c.State = "terminating";
                c.Reason ??= payload.Length > 1 ? BleNames.LlError(payload[1]) ?? "0x" + payload[1].ToString("X2", CultureInfo.InvariantCulture) : null;
                c.BreakPending();
                break;
            case 0x03: // LL_ENC_REQ
                c.Encryption = 1;
                break;
            case 0x05: // LL_START_ENC_REQ: every later non-empty PDU of both directions is encrypted
                c.Encryption = 2;
                break;
        }

        return Annotation(c.Id, flags, missed, null, null);
    }

    private static LinkFlags EncryptionFlag(Connection c) => c.Encryption == 3 ? LinkFlags.ProbablyEncrypted : LinkFlags.Encrypted;

    // LLID 1 and 2: L2CAP fragments.
    private LinkAnnotation OnL2cap(Connection c, int dir, Frame frame, int llid, ReadOnlySpan<byte> payload, LinkFlags flags, int missed)
    {
        if (payload.Length == 0)
        {
            return Annotation(c.Id, flags, missed, null, null); // empty PDU: keep-alive / acknowledgement
        }

        if (c.Encryption == 2 || (c.Encryption == 3 && llid == 1))
        {
            return Annotation(c.Id, flags | EncryptionFlag(c), missed, null, null);
        }

        var state = c.Dir[dir];
        if (llid == 2)
        {
            return OnStart(c, dir, frame, payload, flags, missed);
        }

        // continuation
        if (state.Pending is not { } sdu)
        {
            return Annotation(c.Id, flags, missed, new FragmentInfo(FragmentKind.Orphan, 0, null, false), null);
        }

        var take = Math.Min(payload.Length, sdu.Bytes.Length - sdu.Filled);
        if (take < payload.Length)
        {
            // More bytes than the SDU announced: a fragment was lost or the length is wrong. Never cut silently.
            state.Pending = null;
            sdu.Break();
            return Annotation(c.Id, flags | LinkFlags.Uncertain, missed, new FragmentInfo(FragmentKind.Overrun, sdu.Fragments + 1, sdu, false), null);
        }

        payload[..take].CopyTo(sdu.Bytes.AsSpan(sdu.Filled));
        sdu.Filled += take;
        sdu.Fragments++;
        if ((flags & (LinkFlags.Uncertain | LinkFlags.PossibleRetransmission)) != 0)
        {
            sdu.MarkUncertain(); // this fragment may be a repetition that was not provable: the SDU bytes are not certain
        }

        if (sdu.Filled < sdu.Bytes.Length)
        {
            return Annotation(c.Id, flags, missed, new FragmentInfo(FragmentKind.Middle, sdu.Fragments, sdu, false), null);
        }

        state.Pending = null;
        sdu.Complete(frame);
        var att = InspectSdu(c, dir, frame, sdu.Bytes, sdu.IsUncertain, Doubtful(flags, missed));
        return Annotation(c.Id, sdu.IsUncertain ? flags | LinkFlags.Uncertain : flags, missed, new FragmentInfo(FragmentKind.Last, sdu.Fragments, sdu, false), att);
    }

    // LLID 2: first (or only) fragment of an SDU.
    private LinkAnnotation OnStart(Connection c, int dir, Frame frame, ReadOnlySpan<byte> payload, LinkFlags flags, int missed)
    {
        var state = c.Dir[dir];
        var abandoned = state.Pending is not null;
        state.Pending?.Break();
        state.Pending = null;
        if (payload.Length < 4)
        {
            return Annotation(c.Id, flags, missed, null, null); // not even an L2CAP header: shown as malformed
        }

        var total = 4 + BinaryPrimitives.ReadUInt16LittleEndian(payload);
        var cid = BinaryPrimitives.ReadUInt16LittleEndian(payload[2..]);
        TrackPlausibility(c, state, cid, total);
        if (c.Encryption == 3)
        {
            return Annotation(c.Id, flags | LinkFlags.ProbablyEncrypted, missed, null, null);
        }

        if (payload.Length >= total)
        {
            // complete in one packet
            var att = payload.Length == total ? InspectSdu(c, dir, frame, payload[..total], false, Doubtful(flags, missed)) : null;
            return Annotation(c.Id, flags, missed, abandoned ? new FragmentInfo(FragmentKind.Single, 1, null, true) : null, att);
        }

        if (total > MaxSdu)
        {
            return Annotation(c.Id, flags, missed, new FragmentInfo(FragmentKind.Oversize, 1, null, abandoned), null);
        }

        var sdu = new SduAssembly(total, frame) { Filled = payload.Length, Fragments = 1 };
        payload.CopyTo(sdu.Bytes);
        state.Pending = sdu;
        return Annotation(c.Id, flags, missed, new FragmentInfo(FragmentKind.Start, 1, sdu, abandoned), null);
    }

    // A start fragment whose CID is none of the CIDs LE uses, several times in a row, means the payload is encrypted.
    private static void TrackPlausibility(Connection c, Connection.DirectionState state, int cid, int total)
    {
        var plausible = cid is 4 or 5 or 6 || (cid is >= 0x40 and <= 0x7F);
        if (plausible && total <= MaxSdu * 4)
        {
            state.Implausible = 0;
            if (c.Encryption == 3)
            {
                c.Encryption = 0; // readable headers again: the guess was wrong
            }

            return;
        }

        if (++state.Implausible >= ImplausibleLimit && c.Encryption == 0)
        {
            c.Encryption = 3;
        }
    }

    // ------------------------------------------------------------ ATT

    // Looks at a complete L2CAP SDU; returns ATT facts when it is an ATT PDU (and notes SMP traffic).
    // With <paramref name="uncertain"/> (a fragment may be a repeat) the bytes are not trusted: nothing is learned and the
    // request / response pairing is only a candidate.
    private AttInfo? InspectSdu(Connection c, int dir, Frame frame, ReadOnlySpan<byte> sdu, bool uncertain, bool doubt)
    {
        if (sdu.Length < 5)
        {
            return null;
        }

        var cid = BinaryPrimitives.ReadUInt16LittleEndian(sdu[2..]);
        if (cid == 6)
        {
            c.PairingSeen = true;
        }

        if (cid != 4)
        {
            return null;
        }

        var pdu = sdu[4..];
        var op = pdu[0];
        var cache = Peer(c.Peer);
        var own = c.Dir[dir];
        var other = c.Dir[1 - dir];
        if (dir == 0 && op == AttInspector.WriteReq && !uncertain)
        {
            AttInspector.InferCccd(cache, c.Id, pdu); // no discovery captured: guess a notification switch (a Write Request, answered by the device)
        }

        // The GATT database of the peripheral is addressed by the central's requests and described by its answers.
        var attribute = dir == 0 || op is AttInspector.Notify or AttInspector.Indicate or AttInspector.NotifyMulti or AttInspector.ErrorRsp
            ? ResolvePrimary(cache, c, pdu) : null;
        if (uncertain)
        {
            attribute = null; // the handle may be wrong
        }

        var stream = Stream(c, op, pdu, attribute, uncertain, doubt);
        if (AttInspector.IsRequest(op))
        {
            var previous = own.OpenRequest is not null;
            own.OpenRequest = AttInspector.ParseRequest(op, pdu, frame) with { Uncertain = uncertain };
            return new AttInfo(attribute, null, 0, false, previous, false, stream);
        }

        if (op == AttInspector.Confirm)
        {
            var request = other.OpenRequest;
            other.OpenRequest = null;
            var matched = request is { Opcode: AttInspector.Indicate };
            return new AttInfo(null, matched ? request : null, matched ? request!.Frame.Seq : 0, !matched, false, matched && (request!.Uncertain || uncertain));
        }

        if (op == AttInspector.Indicate)
        {
            own.OpenRequest = new AttRequest(op, 0, 0, null, null, frame, uncertain); // waits for the confirmation
        }

        if (AttInspector.IsResponse(op) || op == AttInspector.ErrorRsp)
        {
            return OnResponse(c, dir, cache, other, op, pdu, attribute, uncertain);
        }

        return new AttInfo(attribute, null, 0, false, false, false, stream);
    }

    // True when the packet may be a repetition or follows missed packets: data in it is not trusted to continue a stream.
    private static bool Doubtful(LinkFlags flags, int missed) =>
        missed > 0 || (flags & (LinkFlags.Uncertain | LinkFlags.PossibleRetransmission | LinkFlags.LikelyRetransmission)) != 0;

    // Feeds the value of a write or notification to the framer of its characteristic (if any).
    // A value whose handle is not certain (uncertain SDU) or that arrives after doubt resets the streams of the connection:
    // a message is only assembled from values that follow each other without any doubt.
    private StreamInfo? Stream(Connection c, byte op, ReadOnlySpan<byte> pdu, AttributeRef? attribute, bool uncertain, bool doubt)
    {
        if (_framers.Count == 0 || op is not (AttInspector.WriteReq or AttInspector.WriteCmd or AttInspector.Notify or AttInspector.Indicate) || pdu.Length < 3)
        {
            return null;
        }

        if (uncertain)
        {
            c.BreakPending();
            return null;
        }

        if (attribute is not { Kind: AttrKind.CharacteristicValue, Uuid: { } uuid, Quality: not AttrQuality.Inferred })
        {
            return null; // no evidence which characteristic this is: nothing is assembled
        }

        var handle = BinaryPrimitives.ReadUInt16LittleEndian(pdu[1..]);
        if (!c.Streams.TryGetValue(handle, out var framer))
        {
            var owner = _framers.FirstOrDefault(f => f.Accepts(uuid));
            if (owner is null || c.Streams.Count >= Connection.MaxStreams)
            {
                return null;
            }

            framer = c.Streams[handle] = owner.Create(uuid);
        }

        return framer.Feed(pdu[3..], doubt);
    }

    // Matches a response with the open request of the other side; discovery responses teach the GATT cache.
    // A request that was open while packets were missed is only a candidate: nothing is learned from the pair and the
    // handle of the request is not shown as the target, because the real request may be one that was missed.
    private static AttInfo OnResponse(Connection c, int dir, GattCache cache, Connection.DirectionState other, byte op,
        ReadOnlySpan<byte> pdu, AttributeRef? attribute, bool uncertain)
    {
        var request = other.OpenRequest;
        var matches = request is not null && (op == AttInspector.ErrorRsp
            ? pdu.Length >= 2 && pdu[1] == request.Opcode
            : AttInspector.ResponseOf(request.Opcode) == op);
        if (!matches)
        {
            return new AttInfo(attribute, null, 0, true, false);
        }

        other.OpenRequest = null;
        if (request!.Uncertain || uncertain)
        {
            return new AttInfo(attribute, request, request.Frame.Seq, false, false, true);
        }

        if (dir == 1 && op != AttInspector.ErrorRsp)
        {
            AttInspector.Learn(cache, c.Id, request, pdu);
        }

        var requested = request.Opcode is AttInspector.ReadReq or AttInspector.ReadBlobReq or AttInspector.WriteReq or AttInspector.PrepareWriteReq
            ? cache.Resolve(request.Handle, c.Id) : null;
        return new AttInfo(requested ?? attribute, request, request.Frame.Seq, false, false);
    }

    private static AttributeRef? ResolvePrimary(GattCache cache, Connection c, ReadOnlySpan<byte> pdu) =>
        AttInspector.PrimaryHandle(pdu) is { } handle ? cache.Resolve(handle, c.Id) : null;

    // ------------------------------------------------------------ helpers

    // The GATT cache of a peer; creates it and evicts the least recently used one beyond MaxPeers.
    private GattCache Peer(string key)
    {
        if (!_peers.TryGetValue(key, out var cache))
        {
            if (_peers.Count >= MaxPeers)
            {
                // Least recently used goes, but never the map of a device that is being followed.
                var active = _byAa.Values.Where(x => x.State == "following").Select(x => x.Peer).ToHashSet();
                var victims = _peers.Values.Where(p => !active.Contains(p.Key)).ToList();
                var oldest = (victims.Count > 0 ? victims : [.. _peers.Values]).OrderBy(p => p.LastUsed).First();
                _peers.Remove(oldest.Key);
            }

            _peers[key] = cache = new GattCache(key);
        }

        cache.LastUsed = ++_use;
        return cache;
    }

    // Annotation without references is shared between frames to save memory.
    private LinkAnnotation Shared(int connectionId, LinkFlags flags)
    {
        if (_shared.TryGetValue((connectionId, flags), out var existing))
        {
            return existing;
        }

        if (_shared.Count >= CacheLimit)
        {
            _shared.Clear();
        }

        return _shared[(connectionId, flags)] = new LinkAnnotation(connectionId, flags, 0, null, null);
    }

    private LinkAnnotation Annotation(int connectionId, LinkFlags flags, int missed, FragmentInfo? fragment, AttInfo? att) =>
        missed == 0 && fragment is null && att is null ? Shared(connectionId, flags) : new LinkAnnotation(connectionId, flags, missed, fragment, att);
}
