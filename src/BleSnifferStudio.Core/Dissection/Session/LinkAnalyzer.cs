// Ingest-time analysis of the frame stream: the part of dissection that needs order and memory.
//
// Called on the reader thread for every frame, in stream order, before the frame becomes visible to anybody
// (and outside the engine's data lock). It tracks connections (from the CONNECT_IND frame and the "I conn" events),
// decides retransmission by SN, collects L2CAP fragments, matches ATT requests with responses and learns the GATT
// database from discovery responses. The result is an immutable LinkAnnotation stored on the frame.
//
// Cost is O(frame length), without I/O and without waiting. All state sits behind one short lock (_lock) that is only
// shared with Snapshot readers (UI / MCP, a few calls per second); an exception inside the analysis marks the frame
// and resets the state of its connection but never reaches the caller.

using System.Buffers.Binary;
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
public sealed class LinkAnalyzer(ILogger log)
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

    private readonly object _lock = new();

    /// <summary>
    /// The analyzer lock (test hook: lets a test prove that no other component waits on it).
    /// </summary>
    internal object Gate => _lock;
    private readonly Dictionary<uint, Connection> _byAa = [];
    private readonly Dictionary<string, GattCache> _peers = [];
    private readonly Dictionary<(int, LinkFlags), LinkAnnotation> _shared = [];
    private Connection? _current;
    private int _nextId = 1;
    private long _use;
    private long _errors;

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
            lock (_lock)
            {
                _errors++;
                _current?.BreakPending();
            }

            log.LogError(ex, "analysing frame failed; the frame is shown without connection details");
            frame.Link = LinkAnnotation.Failed;
        }
    }

    /// <summary>
    /// Connections that are tracked, newest first.
    /// </summary>
    public IReadOnlyList<ConnectionInfo> Connections()
    {
        lock (_lock)
        {
            return [.. _byAa.Values.OrderByDescending(c => c.Id).Select(c => c.ToInfo(_peers.GetValueOrDefault(c.Peer)?.Count ?? 0))];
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
            var peer = _peers.FirstOrDefault(p => string.Equals(p.Key, peerKey, StringComparison.OrdinalIgnoreCase)).Value;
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
                var connection = FindOrCreate(aa, frame);
                connection.State = "following";
                _current = connection;
                ApplyParameters(connection, info);
                break;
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

    // Finds the connection of an access address or creates it (oldest one is dropped beyond MaxConnections).
    private Connection FindOrCreate(uint aa, Frame frame)
    {
        if (_byAa.TryGetValue(aa, out var existing) && existing.State == "connecting")
        {
            return existing; // created by the CONNECT_IND frame just before
        }

        if (existing is not null)
        {
            _byAa.Remove(aa); // the same access address reused: a new connection
        }

        if (_byAa.Count >= MaxConnections)
        {
            var oldest = _byAa.Values.OrderBy(c => c.Id).First();
            _byAa.Remove(oldest.AccessAddress);
        }

        var connection = new Connection(_nextId++, aa) { FirstFrame = frame };
        _byAa[aa] = connection;
        return connection;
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

    // Reads a CONNECT_IND: addresses and parameters of the connection that starts.
    private LinkAnnotation? OnAdvertising(Frame frame)
    {
        var pdu = frame.Pdu;
        if ((pdu[0] & 0x0F) != 0x05 || pdu.Length != 2 + 34 || pdu[1] != 34)
        {
            return null;
        }

        var p = pdu.AsSpan(2);
        var aa = BinaryPrimitives.ReadUInt32LittleEndian(p[12..]);
        _byAa.Remove(aa);
        var connection = FindOrCreate(aa, frame);
        connection.Initiator = BleAdvParser.FormatAddress(p[..6]);
        connection.Advertiser = BleAdvParser.FormatAddress(p.Slice(6, 6));
        connection.Peer = connection.Advertiser;
        connection.IntervalMs = BinaryPrimitives.ReadUInt16LittleEndian(p[22..]) * 1.25;
        connection.Latency = BinaryPrimitives.ReadUInt16LittleEndian(p[24..]);
        connection.TimeoutMs = BinaryPrimitives.ReadUInt16LittleEndian(p[26..]) * 10.0;
        connection.ChannelMap = Convert.ToHexString(p.Slice(28, 4)) + (p[32] & 0x1F).ToString("X2", CultureInfo.InvariantCulture);
        connection.Hop = p[33] & 0x1F;
        connection.ChSel = (pdu[0] & 0x20) != 0 ? 2 : 1;
        _current = connection;
        Peer(connection.Peer); // makes the map known as soon as the connection exists
        return Shared(connection.Id, LinkFlags.None);
    }

    // ------------------------------------------------------------ data channel packets

    private LinkAnnotation? OnData(Frame frame, uint aa)
    {
        if (!_byAa.TryGetValue(aa, out var c))
        {
            c = new Connection(_nextId++, aa) { State = "following" }; // capture without CONNECT_IND: implicit connection
            if (_byAa.Count >= MaxConnections)
            {
                _byAa.Remove(_byAa.Values.OrderBy(x => x.Id).First().AccessAddress);
            }

            _byAa[aa] = c;
            _current ??= c;
        }

        c.FirstFrame ??= frame; // sequence numbers are assigned after the analysis; the frames are read later
        c.LastFrame = frame;
        c.State = c.State == "connecting" ? "following" : c.State;
        var flags = LinkFlags.None;
        if (frame.CrcOk != true)
        {
            return Shared(c.Id, LinkFlags.BadCrc); // a packet with a wrong CRC feeds no state
        }

        var pdu = frame.Pdu;
        if (pdu.Length < 2 || pdu[1] != pdu.Length - 2)
        {
            return Shared(c.Id, LinkFlags.BadLength);
        }

        var dir = (frame.Flags & LineProtocol.FlagDirS2M) != 0 ? 1 : 0;
        var header = pdu[0];
        var llid = header & 0x03;
        var sn = (header >> 3) & 1;
        c.Frames++;
        var missed = MissedEvents(c, frame);
        var gap = (frame.Flags & LineProtocol.FlagGap) != 0;
        if (missed > 0 || gap)
        {
            c.BreakPending();
            flags |= LinkFlags.Uncertain;
        }

        var state = c.Dir[dir];
        if (state.LastSn == sn && missed == 0)
        {
            c.Retransmissions++;
            return Annotation(c.Id, flags | LinkFlags.Retransmission, missed, null, null);
        }

        state.LastSn = sn;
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

    // Connection events skipped between the previous packet and this one (event counter is 16 bit and wraps).
    private static int MissedEvents(Connection c, Frame frame)
    {
        var evt = frame.Decoded.Int("evt") ?? -1;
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
        payload[..take].CopyTo(sdu.Bytes.AsSpan(sdu.Filled));
        sdu.Filled += take;
        sdu.Fragments++;
        if (sdu.Filled < sdu.Bytes.Length)
        {
            return Annotation(c.Id, flags, missed, new FragmentInfo(FragmentKind.Middle, sdu.Fragments, sdu, false), null);
        }

        state.Pending = null;
        sdu.Complete(frame);
        var att = InspectSdu(c, dir, frame, sdu.Bytes);
        return Annotation(c.Id, flags, missed, new FragmentInfo(FragmentKind.Last, sdu.Fragments, sdu, false), att);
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
            var att = payload.Length == total ? InspectSdu(c, dir, frame, payload[..total]) : null;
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
    private AttInfo? InspectSdu(Connection c, int dir, Frame frame, ReadOnlySpan<byte> sdu)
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
        if (dir == 0 && op is AttInspector.WriteReq or AttInspector.WriteCmd)
        {
            AttInspector.InferCccd(cache, c.Id, pdu); // no discovery captured: guess a notification switch
        }

        // The GATT database of the peripheral is addressed by the central's requests and described by its answers.
        var attribute = dir == 0 || op is AttInspector.Notify or AttInspector.Indicate or AttInspector.NotifyMulti or AttInspector.ErrorRsp
            ? ResolvePrimary(cache, c, pdu) : null;
        if (AttInspector.IsRequest(op))
        {
            var previous = own.OpenRequest is not null;
            own.OpenRequest = AttInspector.ParseRequest(op, pdu, frame);
            return new AttInfo(attribute, null, 0, false, previous);
        }

        if (op == AttInspector.Confirm)
        {
            var request = other.OpenRequest;
            other.OpenRequest = null;
            var matched = request is { Opcode: AttInspector.Indicate };
            return new AttInfo(null, matched ? request : null, matched ? request!.Frame.Seq : 0, !matched, false);
        }

        if (op == AttInspector.Indicate)
        {
            own.OpenRequest = new AttRequest(op, 0, 0, null, null, frame); // waits for the confirmation
        }

        if (AttInspector.IsResponse(op) || op == AttInspector.ErrorRsp)
        {
            return OnResponse(c, dir, cache, other, op, pdu, attribute);
        }

        return new AttInfo(attribute, null, 0, false, false);
    }

    // Matches a response with the open request of the other side; discovery responses teach the GATT cache.
    private static AttInfo OnResponse(Connection c, int dir, GattCache cache, Connection.DirectionState other, byte op,
        ReadOnlySpan<byte> pdu, AttributeRef? attribute)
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
        if (dir == 1 && op != AttInspector.ErrorRsp)
        {
            AttInspector.Learn(cache, c.Id, request!, pdu);
        }

        var requested = request!.Opcode is AttInspector.ReadReq or AttInspector.ReadBlobReq or AttInspector.WriteReq or AttInspector.PrepareWriteReq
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
                var oldest = _peers.Values.OrderBy(p => p.LastUsed).First();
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
