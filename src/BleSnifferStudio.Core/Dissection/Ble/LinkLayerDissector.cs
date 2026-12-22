// Link layer dissector: one captured BLE packet (access address, header, payload, CRC).
//
// Advertising channel packets are dissected completely (header, addresses, AD structures, the CONNECT_IND link layer
// data). Data channel packets show the header bits and either an LL control PDU with its parameters or the L2CAP
// payload, which is handed to the next layer (through a reassembled buffer when the SDU spans several packets).
// Everything the packet can not tell by itself (retransmission, missed packets, encryption) comes from the
// LinkAnnotation that the ingest analysis stored on the frame.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Dissector of a whole captured BLE packet.
/// </summary>
internal sealed class LinkLayerDissector : IDissector
{
    private const uint AdvertisingAccessAddress = 0x8E89BED6;
    private const int CrcLength = 3;
    private const int HeaderEnd = 6; // access address 4 + header 2

    private static readonly string[] ScaNames =
        ["251 to 500 ppm", "151 to 250 ppm", "101 to 150 ppm", "76 to 100 ppm", "51 to 75 ppm", "31 to 50 ppm", "21 to 30 ppm", "0 to 20 ppm"];

    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("ble.ll", "Bluetooth LE Link Layer");

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var c = input.Cursor(tree);
        var ctx = input.Context;
        tree.AddProtocol("ll");
        tree.Begin("Bluetooth Low Energy Link Layer", "ll", default, null, c.RangeAt(0, input.Length));
        NextLayer? next = null;
        if (input.Length < HeaderEnd + CrcLength)
        {
            tree.Truncated($"packet of {input.Length} bytes is shorter than the minimum of {HeaderEnd + CrcLength}", c.RestRange);
            tree.End();
            return DissectResult.Done;
        }

        c.Read(4, out var aa);
        var isAdvertising = aa == AdvertisingAccessAddress && ctx.Direction.Length == 0;
        tree.Add("Access Address", "ll.aa", FieldValue.OfUInt(aa), $"0x{aa:X8}" + (isAdvertising ? " (advertising)" : ""), c.RangeAt(0, 4));
        if (ctx.Direction.Length > 0)
        {
            tree.Add("Direction", "ll.dir", FieldValue.OfText(ctx.Direction), ctx.Direction == "M->S" ? "Central to peripheral (M->S)" : "Peripheral to central (S->M)",
                null, 0, NodeFlags.Generated);
        }

        if (ctx.Event is { } evt)
        {
            tree.Add("Connection Event Counter", "ll.event", FieldValue.OfUInt((ulong)evt), evt.ToString(System.Globalization.CultureInfo.InvariantCulture), null, 0, NodeFlags.Generated);
        }

        if (isAdvertising)
        {
            next = Advertising(ref c, tree, input.Length - CrcLength);
        }
        else
        {
            next = Data(ref c, tree, input, ctx.Link);
        }

        Crc(ref c, tree, ctx);
        Notes(tree, ctx.Link);
        tree.End();
        return new DissectResult(next);
    }

    // -------------------------------------------------------------------- advertising channel

    // Returns the advertising data as the next layer (table "ble.adv", key "ad") for PDUs that carry it, so protocols
    // that live in advertising data (vendor protocols) can claim the packet.
    private static NextLayer? Advertising(ref Cursor c, FieldTreeBuilder tree, int payloadEnd)
    {
        c.Read(1, out var h);
        var type = (int)(h & 0x0F);
        var typeName = Protocol.BleAdvParser.PduNames.GetValueOrDefault(type, $"TYPE_{type:X}");
        tree.Begin("Advertising Header", "ll.adv.header", default, null, c.RangeAt(4, 2));
        c.Bits("PDU Type", "ll.adv.type", 4, 0x0F, (int)h, $"{typeName} (0x{type:X})");
        c.Bits("Channel Selection Algorithm #2", "ll.adv.chsel", 4, 0x20, (int)h);
        c.Bits("Tx Address", "ll.adv.txadd", 4, 0x40, (int)h, (h & 0x40) != 0 ? "random (1)" : "public (0)");
        c.Bits("Rx Address", "ll.adv.rxadd", 4, 0x80, (int)h, (h & 0x80) != 0 ? "random (1)" : "public (0)");
        c.U8("Length", "ll.adv.length", out var length, null, Fmt.Dec);
        tree.End();
        tree.AddProtocol("ll.adv");
        var available = Math.Max(0, payloadEnd - c.Position);
        if (length != available)
        {
            tree.Malformed($"length field says {length} payload bytes, the packet has {available}", c.RangeAt(5, 1));
        }

        var count = Math.Min(length, available);
        var payload = new Cursor(c.Rest[..count], 0, c.Position, tree);
        var tx = (h & 0x40) != 0 ? "random" : "public";
        var rx = (h & 0x80) != 0 ? "random" : "public";
        var summary = typeName;
        NextLayer? adData = null;
        switch (type)
        {
            case 0 or 2 or 4 or 6: // ADV_IND, ADV_NONCONN_IND, SCAN_RSP, ADV_SCAN_IND
                if (payload.Address("Advertiser Address", "ll.adv.addr", out var advA, tx))
                {
                    summary += " " + advA;
                    var dataStart = c.Position + payload.Position; // absolute offset of the first AD structure
                    adData = payload.Remaining > 0 ? new NextLayer("ble.adv", "ad", 0, dataStart, payload.Remaining) : null;
                    var name = AdvertisingData(ref payload, tree);
                    summary += name is null ? "" : $" \"{name}\"";
                }
                else
                {
                    payload.Short("advertiser address", 6);
                }

                break;
            case 1: // ADV_DIRECT_IND
                if (payload.Address("Advertiser Address", "ll.adv.addr", out var direct, tx) && payload.Address("Target Address", "ll.adv.target", out _, rx))
                {
                    summary += " " + direct;
                }
                else
                {
                    payload.Short("directed advertising addresses", 12);
                }

                break;
            case 3: // SCAN_REQ
                if (payload.Address("Scanner Address", "ll.adv.scana", out var scanner, tx) && payload.Address("Advertiser Address", "ll.adv.addr", out var target, rx))
                {
                    summary += $" {scanner} -> {target}";
                }
                else
                {
                    payload.Short("scan request addresses", 12);
                }

                break;
            case 5: // CONNECT_IND
                summary += ConnectInd(ref payload, tree, tx, rx, (h & 0x20) != 0);
                break;
            case 7:
                payload.Bytes(payload.Remaining, "Extended header (not decoded)", "ll.adv.ext", out _);
                break;
        }

        payload.Leftover();
        c.Skip(count);
        tree.SetSummary(summary);
        return adData;
    }

    private static string? AdvertisingData(ref Cursor payload, FieldTreeBuilder tree)
    {
        if (payload.Remaining == 0)
        {
            return null;
        }

        tree.Begin("Advertising Data", "ad", default, null, payload.RestRange);
        var name = AdStructures.Dissect(ref payload, tree);
        tree.End();
        return name;
    }

    // CONNECT_IND: initiator, advertiser and the 22 byte LLData; returns the summary suffix.
    private static string ConnectInd(ref Cursor p, FieldTreeBuilder tree, string tx, string rx, bool chsel2)
    {
        if (!p.Address("Initiator Address", "ll.conn.inita", out var initiator, tx) || !p.Address("Advertiser Address", "ll.adv.addr", out var advertiser, rx))
        {
            p.Short("CONNECT_IND addresses", 12);
            return "";
        }

        if (p.Remaining < 22)
        {
            p.Short("CONNECT_IND link layer data", 22);
            return $" {initiator} -> {advertiser}";
        }

        tree.Begin("Link Layer Data", "ll.conn", default, null, p.RangeAt(p.Position, 22));
        p.U32("Access Address", "ll.conn.aa", out var aa);
        p.U24("CRC Init", "ll.conn.crcinit", out _);
        p.U8("Transmit Window Size", "ll.conn.winsize", out _, null, Fmt.Dec);
        p.U16("Transmit Window Offset", "ll.conn.winoffset", out _, null, Fmt.Hex, "ms", 1.25);
        p.U16("Connection Interval", "ll.conn.interval", out var interval, null, Fmt.Hex, "ms", 1.25);
        p.U16("Peripheral Latency", "ll.conn.latency", out _, null, Fmt.Dec);
        p.U16("Supervision Timeout", "ll.conn.timeout", out _, null, Fmt.Hex, "ms", 10);
        p.Bytes(5, "Channel Map", "ll.conn.chmap", out _);
        p.U8("Hop and SCA", "ll.conn.hopsca", out var hs, null, Fmt.Hex, show: false);
        var at = p.Position - 1;
        p.Bits("Hop Increment", "ll.conn.hop", at, 0x1F, hs);
        p.Bits("Sleep Clock Accuracy", "ll.conn.sca", at, 0xE0, hs, $"{ScaNames[hs >> 5]} ({hs >> 5})");
        tree.End();
        tree.Add("Channel Selection", "ll.conn.chsel", FieldValue.OfUInt(chsel2 ? 2UL : 1UL), chsel2 ? "algorithm #2 offered" : "algorithm #1", null, 0, NodeFlags.Generated);
        return $" {initiator} -> {advertiser} aa={aa:X8} interval={interval * 1.25:0.##} ms";
    }

    // -------------------------------------------------------------------- data channel

    private static NextLayer? Data(ref Cursor c, FieldTreeBuilder tree, in DissectInput input, LinkAnnotation? ann)
    {
        var ctx = input.Context;
        c.Read(1, out var h);
        var llid = (int)(h & 3);
        string[] llidNames = ["reserved", "Continuation fragment of an L2CAP message, or an empty PDU", "Start of an L2CAP message or a complete L2CAP message", "LL Control PDU"];
        tree.Begin("Data Header", "ll.data.header", default, null, c.RangeAt(4, 2));
        c.Bits("LLID", "ll.llid", 4, 0x03, (int)h, $"{llidNames[llid]} ({llid})");
        c.Bits("Next Expected Sequence Number", "ll.nesn", 4, 0x04, (int)h);
        c.Bits("Sequence Number", "ll.sn", 4, 0x08, (int)h);
        c.Bits("More Data", "ll.md", 4, 0x10, (int)h);
        c.Bits("CTE Info Present", "ll.cp", 4, 0x20, (int)h);
        c.U8("Length", "ll.length", out var length, null, Fmt.Dec);
        tree.End();
        tree.AddProtocol("ll.data");
        var available = Math.Max(0, input.Length - CrcLength - c.Position);
        if (length != available)
        {
            tree.Malformed($"length field says {length} payload bytes, the packet has {available}", c.RangeAt(5, 1));
        }

        var count = Math.Min(length, available);
        var payloadAt = c.Position;
        var payload = new Cursor(c.Rest[..count], 0, payloadAt, tree);
        c.Skip(count);
        var prefix = ctx.Direction + " ";
        if (count > 0 && ann is { } a && a.Has(LinkFlags.Encrypted | LinkFlags.ProbablyEncrypted))
        {
            var probable = a.Has(LinkFlags.ProbablyEncrypted) && !a.Has(LinkFlags.Encrypted);
            tree.Add($"Encrypted payload ({count} bytes, the last 4 are the MIC)" + (probable ? " - probably" : ""), "ll.encrypted", FieldValue.OfBytes(input.Bytes.Slice(payloadAt, count)),
                null, payload.RestRange, 0, probable ? NodeFlags.Encrypted | NodeFlags.Inferred : NodeFlags.Encrypted);
            tree.SetSummary(prefix + $"Encrypted payload, {count} bytes");
            return null;
        }

        if (ann is { } r && r.Has(LinkFlags.Retransmission | LinkFlags.LikelyRetransmission))
        {
            tree.SetSummary(prefix + (r.Has(LinkFlags.Retransmission) ? "Retransmission" : "Likely retransmission"));
            payload.Leftover("Payload (repeats the previous packet, not dissected again)");
            return null;
        }

        if ((h & 0x20) != 0 && payload.Remaining > 0)
        {
            payload.U8("CTE Info", "ll.cteinfo", out _);
        }

        return llid switch
        {
            3 => Control(ref payload, tree, prefix),
            1 or 2 => L2capPayload(ref payload, tree, llid, ann, prefix),
            _ => Reserved(ref payload, tree, prefix),
        };
    }

    private static NextLayer? Reserved(ref Cursor payload, FieldTreeBuilder tree, string prefix)
    {
        tree.Malformed("LLID 0 is reserved", payload.RestRange);
        payload.Leftover();
        tree.SetSummary(prefix + "Reserved LLID");
        return null;
    }

    private static NextLayer? Control(ref Cursor payload, FieldTreeBuilder tree, string prefix)
    {
        if (payload.Remaining == 0)
        {
            tree.Malformed("LL control PDU without payload");
            tree.SetSummary(prefix + "LL control (empty)");
            return null;
        }

        tree.Begin("LL Control PDU", "ll.control", default, null, payload.RestRange);
        tree.AddProtocol("ll.control");
        var name = LlControl.Dissect(ref payload, tree);
        tree.End();
        tree.SetSummary(prefix + name);
        return null;
    }

    // LLID 1 / 2: decides whether an L2CAP message can be dissected now and where its bytes are.
    private static NextLayer? L2capPayload(ref Cursor payload, FieldTreeBuilder tree, int llid, LinkAnnotation? ann, string prefix)
    {
        if (payload.Remaining == 0)
        {
            tree.SetSummary(prefix + "Empty PDU");
            return null;
        }

        var fragment = ann?.Fragment;
        if (fragment is { Kind: FragmentKind.Last, Sdu: { IsComplete: true } sdu })
        {
            if (sdu.IsUncertain)
            {
                tree.Note("reassembled from fragments that may include a repeated packet: the content is not certain and nothing is learned from it", NodeFlags.Warning);
            }

            var index = tree.AddBuffer("Reassembled L2CAP SDU", sdu.Bytes);
            tree.Add($"Reassembled L2CAP SDU ({sdu.Bytes.Length} bytes from {fragment.Index} fragments, first fragment in frame {sdu.FirstFrame.Seq})", "ll.reassembled",
                FieldValue.OfUInt((ulong)sdu.Bytes.Length), null, payload.RestRange, 0, NodeFlags.Info);
            payload.Skip(payload.Remaining);
            return new NextLayer("l2cap", "pdu", index, 0, sdu.Bytes.Length);
        }

        if (fragment is not null)
        {
            Fragment(ref payload, tree, fragment, prefix);
            return null;
        }

        if (llid == 1)
        {
            tree.Note("continuation fragment without reassembly information", NodeFlags.Info);
            payload.Bytes(payload.Remaining, "L2CAP continuation fragment", "l2cap.fragment", out _);
            tree.SetSummary(prefix + "L2CAP continuation fragment");
            return null;
        }

        var range = payload.RestRange;
        var length = payload.Remaining;
        payload.Skip(length);
        return new NextLayer("l2cap", "pdu", range.Buffer, range.Offset, length);
    }

    private static void Fragment(ref Cursor payload, FieldTreeBuilder tree, FragmentInfo fragment, string prefix)
    {
        var sdu = fragment.Sdu;
        var done = sdu is { IsComplete: true } ? sdu.CompletedBy : null;
        var where = done is null ? "" : $", reassembled in frame {done.Seq}";
        var (text, flags, summary) = fragment.Kind switch
        {
            FragmentKind.Start => ($"L2CAP fragment {fragment.Index}: start of an SDU of {sdu?.Bytes.Length} bytes{where}",
                sdu is { IsBroken: true } ? NodeFlags.Warning : NodeFlags.Info, "L2CAP start fragment"),
            FragmentKind.Middle => ($"L2CAP fragment {fragment.Index}: continues an SDU{where}", sdu is { IsBroken: true } ? NodeFlags.Warning : NodeFlags.Info,
                "L2CAP continuation fragment"),
            FragmentKind.Orphan => ("L2CAP continuation without a start fragment (the start was missed or the SDU was abandoned)", NodeFlags.Warning,
                "L2CAP orphan fragment"),
            FragmentKind.Overrun => ("L2CAP continuation carries more bytes than the SDU announced: a fragment was missed or the length is wrong, the SDU is dropped", NodeFlags.Warning,
                "L2CAP fragment (overrun)"),
            FragmentKind.Oversize => ($"L2CAP start fragment of an SDU of more than {LinkAnalyzer.MaxSdu} bytes: not reassembled", NodeFlags.Warning,
                "L2CAP start fragment (oversize)"),
            _ => ("L2CAP message (an unfinished message before it was abandoned)", NodeFlags.Warning, "L2CAP"),
        };
        if (sdu is { IsBroken: true })
        {
            text += " - incomplete: packets were missed";
        }

        tree.Note(text, flags);
        payload.Bytes(payload.Remaining, "L2CAP fragment data", "l2cap.fragment", out _);
        tree.SetSummary(prefix + summary + (sdu is { IsBroken: true } ? " (incomplete)" : ""));
    }

    // -------------------------------------------------------------------- common

    private static void Crc(ref Cursor c, FieldTreeBuilder tree, DissectContext ctx)
    {
        var at = c.Position;
        if (c.Read(CrcLength, out var crc))
        {
            tree.Add("CRC", "ll.crc", FieldValue.OfUInt(crc), $"0x{crc:X6} ({(ctx.CrcOk ? "good" : "bad")})", c.RangeAt(at, CrcLength), 0,
                ctx.CrcOk ? NodeFlags.None : NodeFlags.Warning);
        }
    }

    private static void Notes(FieldTreeBuilder tree, LinkAnnotation? a)
    {
        if (a is null)
        {
            return;
        }

        if (a.Has(LinkFlags.BadCrc))
        {
            tree.Note("CRC error: the content was not used for connection tracking", NodeFlags.Warning);
        }

        if (a.Has(LinkFlags.BadLength))
        {
            tree.Note("the length field does not match the packet", NodeFlags.Warning);
        }

        if (a.Has(LinkFlags.Retransmission))
        {
            tree.Note("retransmission: same sequence number as the previous packet of this direction", NodeFlags.Warning);
        }

        if (a.Has(LinkFlags.LikelyRetransmission))
        {
            tree.Note("likely retransmission: same sequence number and the same payload as the previous packet of this direction (the acknowledgement was probably lost); it is not added to a reassembly", NodeFlags.Warning);
        }

        if (a.Has(LinkFlags.PossibleRetransmission))
        {
            tree.Note("possible retransmission: same sequence number as the previous packet of this direction, but packets may have been missed, so it is analysed like a new packet", NodeFlags.Warning);
        }

        if (a.MissedEvents > 0)
        {
            tree.Note($"{a.MissedEvents} connection event(s) without a captured packet before this one", NodeFlags.Warning);
        }

        if (a.Has(LinkFlags.Uncertain))
        {
            tree.Note("packets were missed around this one: retransmission and reassembly results may be wrong", NodeFlags.Warning);
        }

        if (a.Has(LinkFlags.AnalysisError))
        {
            tree.Note("the connection analysis failed for this frame", NodeFlags.Error);
        }

        if (a.ConnectionId > 0)
        {
            tree.Add("Connection", "ll.connection", FieldValue.OfUInt((ulong)a.ConnectionId), $"#{a.ConnectionId}", null, 0, NodeFlags.Generated);
        }
    }
}
