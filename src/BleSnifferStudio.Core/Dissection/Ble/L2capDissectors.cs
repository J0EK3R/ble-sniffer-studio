// L2CAP basic header and the LE signaling channel (Core Spec Vol 3 Part A).

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Dissects the L2CAP basic header (length, channel id) and chooses the protocol of the channel.
/// </summary>
internal sealed class L2capDissector : IDissector
{
    /// <summary>
    /// The channel ids LE links use for ATT, signaling and security.
    /// </summary>
    public const int CidAtt = 4, CidSignaling = 5, CidSmp = 6;

    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("ble.l2cap", "L2CAP");

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var c = input.Cursor(tree);
        tree.AddProtocol("l2cap");
        tree.Begin("Logical Link Control and Adaptation Protocol", "l2cap", default, null, c.RangeAt(0, input.Length));
        ushort length = 0, cid = 0;
        if (!c.U16("Length", "l2cap.length", out length, null, Fmt.Dec) || !c.U16("CID", "l2cap.cid", out cid, Name))
        {
            c.Short("L2CAP header", 4);
            tree.End();
            tree.SetSummary("L2CAP (incomplete header)");
            return DissectResult.Done;
        }

        if (length != c.Remaining)
        {
            tree.Malformed($"length field says {length} bytes, {c.Remaining} are present", c.RangeAt(0, 2));
        }

        var count = Math.Min(length, c.Remaining);
        var payloadStart = c.Position;
        tree.End();
        tree.SetSummary($"L2CAP CID 0x{cid:X4}, {count} bytes");
        if (cid >= 0x40)
        {
            tree.Note("dynamic channel (for example LE credit based flow control): content not dissected", NodeFlags.Info);
        }

        return new DissectResult(new NextLayer("l2cap.cid", cid.ToString("X4", System.Globalization.CultureInfo.InvariantCulture), input.Buffer,
            input.Offset + payloadStart, count, Required: true));
    }

    private static string? Name(int cid) => cid switch
    {
        CidAtt => "Attribute Protocol", CidSignaling => "LE L2CAP Signaling", CidSmp => "Security Manager Protocol", >= 0x40 => "dynamic channel", _ => null,
    };
}

/// <summary>
/// Dissects the LE signaling channel: connection parameter update and LE credit based connections.
/// </summary>
internal sealed class L2capSignalingDissector : IDissector
{
    private static readonly Dictionary<int, string> Codes = new()
    {
        [0x01] = "Command Reject", [0x06] = "Disconnection Request", [0x07] = "Disconnection Response",
        [0x12] = "Connection Parameter Update Request", [0x13] = "Connection Parameter Update Response",
        [0x14] = "LE Credit Based Connection Request", [0x15] = "LE Credit Based Connection Response", [0x16] = "LE Flow Control Credit",
        [0x17] = "Credit Based Connection Request", [0x18] = "Credit Based Connection Response", [0x19] = "Credit Based Reconfigure Request",
        [0x1A] = "Credit Based Reconfigure Response",
    };

    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("ble.l2cap.signaling", "LE L2CAP signaling");

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var c = input.Cursor(tree);
        tree.AddProtocol("l2cap.sig");
        var summary = "L2CAP signaling";
        while (c.Remaining > 0)
        {
            var start = c.Position;
            tree.Begin("L2CAP LE Signaling Command", "l2cap.sig", default, null, c.RangeAt(start, c.Remaining));
            if (!c.U8("Code", "l2cap.sig.code", out var code, i => Codes.GetValueOrDefault(i)) || !c.U8("Identifier", "l2cap.sig.id", out _)
                || !c.U16("Length", "l2cap.sig.length", out var length, null, Fmt.Dec))
            {
                c.Short("signaling command header", 4);
                tree.End();
                break;
            }

            summary = "L2CAP " + (Codes.GetValueOrDefault(code) ?? $"signaling command 0x{code:X2}");
            var count = Math.Min((int)length, c.Remaining);
            var body = new Cursor(c.Rest[..count], input.Buffer, input.Offset + c.Position, tree);
            Body(ref body, tree, code);
            body.Leftover();
            c.Skip(count);
            if (length > count)
            {
                tree.Truncated($"command announces {length} bytes, {count} present", c.RestRange);
            }

            tree.End();
        }

        tree.SetSummary(summary);
        return DissectResult.Done;
    }

    private static void Body(ref Cursor c, FieldTreeBuilder tree, int code)
    {
        switch (code)
        {
            case 0x01:
                c.U16("Reason", "l2cap.sig.reason", out _);
                break;
            case 0x06 or 0x07:
                c.U16("Destination CID", "l2cap.sig.dcid", out _);
                c.U16("Source CID", "l2cap.sig.scid", out _);
                break;
            case 0x12:
                c.U16("Interval Min", "l2cap.sig.intervalmin", out _, null, Fmt.Hex, "ms", 1.25);
                c.U16("Interval Max", "l2cap.sig.intervalmax", out _, null, Fmt.Hex, "ms", 1.25);
                c.U16("Peripheral Latency", "l2cap.sig.latency", out _, null, Fmt.Dec);
                c.U16("Timeout Multiplier", "l2cap.sig.timeout", out _, null, Fmt.Hex, "ms", 10);
                break;
            case 0x13:
                c.U16("Result", "l2cap.sig.result", out _, r => r switch { 0 => "Accepted", 1 => "Rejected", _ => null });
                break;
            case 0x14:
                c.U16("LE PSM", "l2cap.sig.psm", out _);
                c.U16("Source CID", "l2cap.sig.scid", out _);
                c.U16("MTU", "l2cap.sig.mtu", out _, null, Fmt.Dec);
                c.U16("MPS", "l2cap.sig.mps", out _, null, Fmt.Dec);
                c.U16("Initial Credits", "l2cap.sig.credits", out _, null, Fmt.Dec);
                break;
            case 0x15:
                c.U16("Destination CID", "l2cap.sig.dcid", out _);
                c.U16("MTU", "l2cap.sig.mtu", out _, null, Fmt.Dec);
                c.U16("MPS", "l2cap.sig.mps", out _, null, Fmt.Dec);
                c.U16("Initial Credits", "l2cap.sig.credits", out _, null, Fmt.Dec);
                c.U16("Result", "l2cap.sig.result", out _);
                break;
            case 0x16:
                c.U16("CID", "l2cap.sig.cid", out _);
                c.U16("Credits", "l2cap.sig.credits", out _, null, Fmt.Dec);
                break;
        }
    }
}
