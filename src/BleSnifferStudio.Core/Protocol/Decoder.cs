// Decoder: firmware text line -> Frame objects (port of decoder.py).
//
// Runs in the serial reader thread (one line at a time, in stream order), so it needs no locking of its own.
// Two pieces of state matter:
//  * the decode context: how XN297L captures are interpreted. The engine swaps it right after the dongle
//    acknowledged "stop"; each frame remembers the generation it was decoded with.
//  * the timebase: the device clock is a wrapping 32 bit microsecond counter. Each frame gets
//    ts_us = anchor_host + (dev_us - anchor_dev) where the anchor is the host arrival time of the first packet.
//    The anchor is renewed when the result drifts more than DriftLimitUs from the arrival time; every renewal
//    increments the epoch.

using BleSnifferStudio.Model;

namespace BleSnifferStudio.Protocol;

/// <summary>
/// Turns firmware lines into frames and keeps the timebase.
/// </summary>
public sealed class Decoder
{
    /// <summary>
    /// Allowed difference between the mapped device time and the host arrival time before re-anchoring.
    /// </summary>
    public const long DriftLimitUs = 2_000_000;

    /// <summary>
    /// <c>pdu</c> value of data channel packets of a followed connection.
    /// </summary>
    public const string PduData = "DATA";

    private readonly ClockAligner? _aligner;
    private TimeUnwrapper _unwrapper = new();
    private (long HostUs, long DevUs)? _anchor;

    /// <summary>
    /// Creates a decoder; <paramref name="align"/> selects the drift tracking timebase of the multi dongle mode (default: the
    /// classic anchor on the first packet).
    /// </summary>
    public Decoder(bool align = false) => _aligner = align ? new ClockAligner() : null;

    /// <summary>
    /// Current decode context.
    /// </summary>
    public DecodeContext Ctx { get; private set; } = new();

    /// <summary>
    /// Timebase epoch (increments on every re-anchoring).
    /// </summary>
    public int Epoch { get; private set; }

    /// <summary>
    /// Uses <paramref name="ctx"/> for all following lines.
    /// </summary>
    public void SetContext(DecodeContext ctx) => Ctx = ctx;

    /// <summary>
    /// Forgets the device clock (dongle restart, start): the next packet re-anchors.
    /// </summary>
    public void ResetTimebase()
    {
        _unwrapper = new TimeUnwrapper();
        _anchor = null;
        _aligner?.Reset();
        Epoch++;
    }

    /// <summary>
    /// Device time that corresponds to the host time <paramref name="rxUs"/> (0 before the first packet).
    /// </summary>
    public long DeviceTime(long rxUs) =>
        _aligner is not null ? _aligner.DeviceTime(rxUs) : _anchor is null ? 0 : _anchor.Value.DevUs + (rxUs - _anchor.Value.HostUs);

    /// <summary>
    /// Creates a frame that has no device time (markers, drops), stamped with the host clock.
    /// </summary>
    public Frame HostFrame(string kind, long rxUs) => new()
    {
        Kind = kind, TsUs = rxUs, DevUs = DeviceTime(rxUs), Epoch = Epoch, Gen = Ctx.Gen, Ctx = Ctx,
    };

    /// <summary>
    /// Decodes one firmware line received at host time <paramref name="rxUs"/> (UTC epoch microseconds).
    /// Returns the frames (possibly none), or null if the line is not recognised.
    /// </summary>
    public IReadOnlyList<Frame>? DecodeLine(string line, long rxUs)
    {
        if (line.StartsWith("B ", StringComparison.Ordinal))
        {
            var packet = LineProtocol.ParseBleLine(line);
            return packet is null ? null : [BleFrame(packet, rxUs)];
        }

        if (line.StartsWith("P ", StringComparison.Ordinal))
        {
            var packet = LineProtocol.ParsePacketLine(line);
            return packet is null ? null : [XnFrame(packet, rxUs)];
        }

        return line.StartsWith("I ", StringComparison.Ordinal) ? InfoFrames(line, rxUs) : null;
    }

    // Returns (ts_us, dev_us) for the raw device time of a line received at rxUs.
    private (long TsUs, long DevUs) Timestamp(long tUs, long rxUs)
    {
        var dev = _unwrapper.Unwrap(tUs);
        if (_aligner is not null)
        {
            if (_aligner.Jumped(dev, rxUs, DriftLimitUs))
            {
                _aligner.Reset();
                Epoch++;
            }

            return (_aligner.Map(dev, rxUs), dev);
        }

        if (_anchor is { } a && Math.Abs(a.HostUs + dev - a.DevUs - rxUs) > DriftLimitUs)
        {
            _anchor = null;
            Epoch++;
        }

        var anchor = _anchor ??= (rxUs, dev);
        return (anchor.HostUs + dev - anchor.DevUs, dev); // one read: a concurrent reset cannot turn it into null
    }

    // Frame with timestamps and generation filled in.
    private Frame Base(string kind, long tUs, long rxUs)
    {
        var (ts, dev) = Timestamp(tUs, rxUs);
        return new Frame { Kind = kind, TsUs = ts, DevUs = dev, Epoch = Epoch, Gen = Ctx.Gen, Ctx = Ctx };
    }

    private Frame BleFrame(BlePacket packet, long rxUs)
    {
        var frame = Base(FrameKinds.Ble, packet.TUs, rxUs);
        frame.Channel = packet.Channel;
        frame.Rssi = packet.Rssi;
        frame.CrcOk = packet.CrcOk;
        frame.Flags = packet.Flags;
        frame.Phy = packet.Phy;
        frame.Data = packet.Data;
        frame.Pdu = packet.Data[BleAdvParser.AaLen..^BleAdvParser.CrcLen];
        var aa = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(packet.Data);
        frame.Decoded["aa"] = aa.ToString("X8");
        if ((packet.Flags & LineProtocol.FlagData) != 0)
        {
            AddDataFields(frame.Decoded, packet);
        }
        else if (aa == BlePhdr.AdvAccessAddress)
        {
            AddAdvFields(frame.Decoded, packet.Data);
        }

        return frame;
    }

    private static void AddDataFields(FieldBag fields, BlePacket packet)
    {
        fields["pdu"] = PduData;
        fields["dir"] = (packet.Flags & LineProtocol.FlagDirS2M) != 0 ? "S->M" : "M->S";
        fields["evt"] = packet.Evt;
        fields["llid"] = packet.Data[BleAdvParser.AaLen] & 0x03;
        fields["ll"] = BleAdvParser.DescribeDataPdu(packet.Data);
        if ((packet.Flags & LineProtocol.FlagAnchor) != 0)
        {
            fields["anchor"] = true;
        }

        if ((packet.Flags & LineProtocol.FlagGap) != 0)
        {
            fields["gap"] = true;
        }
    }

    private static void AddAdvFields(FieldBag fields, byte[] data)
    {
        var pdu = BleAdvParser.ParseAdvPacket(data);
        if (pdu is null)
        {
            return;
        }

        fields["pdu"] = pdu.TypeName;
        fields["tx"] = pdu.TxAdd;
        if (!string.IsNullOrEmpty(pdu.AdvAddr))
        {
            fields["adv"] = pdu.AdvAddr;
        }

        if (!string.IsNullOrEmpty(pdu.TargetAddr))
        {
            fields["target"] = pdu.TargetAddr;
        }

        if (!string.IsNullOrEmpty(pdu.Name))
        {
            fields["name"] = pdu.Name;
        }

        fields["conn"] = pdu.Connectable;
    }

    private Frame XnFrame(XnPacket packet, long rxUs)
    {
        var ctx = Ctx;
        var frame = Base(FrameKinds.Xn, packet.TUs, rxUs);
        frame.Channel = packet.Channel;
        frame.Rssi = packet.Rssi;
        frame.Data = Xn297l.FrameBytes(packet.Data, ctx.Promiscuous, ctx.Raw);
        if (ctx.Raw)
        {
            // raw capture: sync word followed by the undecoded bytes, no CRC to check
            frame.CrcOk = true;
            frame.Pdu = frame.Data;
            var split = Math.Min(ctx.AddrLen, frame.Data.Length);
            frame.Decoded["sync"] = Convert.ToHexString(frame.Data.AsSpan(0, split));
            frame.Decoded["raw"] = Convert.ToHexString(frame.Data.AsSpan(split));
            return frame;
        }

        var result = Xn297l.DecodeFrame(frame.Data, ctx.AddrLen, ctx.PayloadLen, ctx.Scrambled);
        if (result is null)
        {
            frame.CrcOk = false; // no length with a valid CRC: keep the bytes only
            return frame;
        }

        frame.CrcOk = result.CrcOk;
        frame.Pdu = result.Payload;
        frame.Decoded["addr"] = Convert.ToHexString(result.AddressTx);
        frame.Decoded["plen"] = result.PayloadLen;
        frame.Decoded["payload"] = Convert.ToHexString(result.Payload);
        return frame;
    }

    private IReadOnlyList<Frame>? InfoFrames(string line, long rxUs)
    {
        var conn = LineProtocol.ParseConnLine(line);
        if (conn is not null)
        {
            return [ConnFrame(conn, rxUs)];
        }

        var drop = LineProtocol.ParseDropLine(line);
        if (drop is not null)
        {
            var frame = HostFrame(FrameKinds.Conn, rxUs);
            frame.Info = new FieldBag { ["ev"] = "drop", ["n"] = drop.Value };
            return [frame];
        }

        return LineProtocol.ParseInfoLine(line) is not null ? [] : null;
    }

    // Frame for "I conn new|upd|lost"; times come from the line's t= field when present.
    private Frame ConnFrame(ConnLine conn, long rxUs)
    {
        var f = conn.Fields;
        var t = LineProtocol.ConnInt(f, "t", -1);
        var frame = t >= 0 ? Base(FrameKinds.Conn, t, rxUs) : HostFrame(FrameKinds.Conn, rxUs);
        var info = new FieldBag { ["ev"] = conn.Kind };
        if (f.TryGetValue("aa", out var aa))
        {
            info["aa"] = aa.ToUpperInvariant();
        }

        foreach (var (src, dst, factor) in new[] { ("int", "int_ms", 1.25), ("to", "to_ms", 10.0) })
        {
            if (f.ContainsKey(src))
            {
                var value = LineProtocol.ConnInt(f, src) * factor;
                info[dst] = value == Math.Floor(value) ? (object)(long)value : value;
            }
        }

        foreach (var key in new[] { "lat", "evt", "hop", "chsel", "sca" })
        {
            if (f.ContainsKey(key))
            {
                info[key] = (int)LineProtocol.ConnInt(f, key);
            }
        }

        foreach (var key in new[] { "map", "reason" })
        {
            if (f.TryGetValue(key, out var text))
            {
                info[key] = text;
            }
        }

        frame.Info = info;
        return frame;
    }
}
