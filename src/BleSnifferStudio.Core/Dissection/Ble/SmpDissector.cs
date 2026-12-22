// Security Manager Protocol (Core Spec Vol 3 Part H): field level only. Keys are shown as bytes, nothing is derived.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Dissects SMP commands so that pairing before encryption is visible.
/// </summary>
internal sealed class SmpDissector : IDissector
{
    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("ble.smp", "Security Manager Protocol");

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var c = input.Cursor(tree);
        tree.AddProtocol("smp");
        tree.Begin("Security Manager Protocol", "smp", default, null, c.RangeAt(0, input.Length));
        if (!c.U8("Code", "smp.code", out var code, BleNames.SmpCode))
        {
            tree.Truncated("empty SMP PDU");
            tree.End();
            return DissectResult.Done;
        }

        Body(ref c, tree, code);
        if (c.Remaining > 0)
        {
            tree.Malformed($"{c.Remaining} unexpected byte(s)", c.RestRange);
            c.Skip(c.Remaining);
        }

        tree.End();
        tree.SetSummary("SMP " + (BleNames.SmpCode(code) ?? $"command 0x{code:X2}"));
        return DissectResult.Done;
    }

    private static void Body(ref Cursor c, FieldTreeBuilder tree, byte code)
    {
        switch (code)
        {
            case 0x01 or 0x02:
                Pairing(ref c, tree);
                break;
            case 0x03:
                Need(ref c, c.Bytes(16, "Confirm Value", "smp.confirm", out _), 16);
                break;
            case 0x04:
                Need(ref c, c.Bytes(16, "Random Value", "smp.random", out _), 16);
                break;
            case 0x05:
                Need(ref c, c.U8("Reason", "smp.reason", out _, BleNames.SmpError), 1);
                break;
            case 0x06:
                Need(ref c, c.Bytes(16, "Long Term Key", "smp.ltk", out _), 16);
                break;
            case 0x07:
                Need(ref c, c.U16("EDIV", "smp.ediv", out _) && c.Bytes(8, "Rand", "smp.rand", out _), 10);
                break;
            case 0x08:
                Need(ref c, c.Bytes(16, "Identity Resolving Key", "smp.irk", out _), 16);
                break;
            case 0x09:
                Need(ref c, c.U8("Address Type", "smp.addrtype", out _, t => t == 0 ? "public" : t == 1 ? "random" : null) && c.Address("Address", "smp.addr", out _), 7);
                break;
            case 0x0A:
                Need(ref c, c.Bytes(16, "Signature Resolving Key", "smp.csrk", out _), 16);
                break;
            case 0x0B:
                AuthReq(ref c, tree, "AuthReq");
                break;
            case 0x0C:
                Need(ref c, c.Bytes(32, "Public Key X", "smp.keyx", out _) && c.Bytes(32, "Public Key Y", "smp.keyy", out _), 64);
                break;
            case 0x0D:
                Need(ref c, c.Bytes(16, "DHKey Check", "smp.dhkeycheck", out _), 16);
                break;
            case 0x0E:
                Need(ref c, c.U8("Notification Type", "smp.keypress", out _), 1);
                break;
        }
    }

    // Reports a short PDU when the read failed.
    private static void Need(ref Cursor c, bool ok, int bytes)
    {
        if (!ok)
        {
            c.Short("SMP command", bytes);
        }
    }

    private static void Pairing(ref Cursor c, FieldTreeBuilder tree)
    {
        if (!c.U8("IO Capability", "smp.io", out _, BleNames.IoCapability) || !c.U8("OOB Data Flag", "smp.oob", out _))
        {
            c.Short("pairing parameters", 2);
            return;
        }

        AuthReq(ref c, tree, "AuthReq");
        if (!c.U8("Maximum Encryption Key Size", "smp.keysize", out _, null, Fmt.Dec))
        {
            return;
        }

        KeyDistribution(ref c, tree, "Initiator Key Distribution", "smp.initkeys");
        KeyDistribution(ref c, tree, "Responder Key Distribution", "smp.respkeys");
    }

    private static void AuthReq(ref Cursor c, FieldTreeBuilder tree, string label)
    {
        if (!c.U8(label, "smp.authreq", out var v, null, Fmt.Hex, show: false))
        {
            c.Short("AuthReq", 1);
            return;
        }

        var at = c.Position - 1;
        tree.Begin(label, "smp.authreq", FieldValue.OfUInt(v), $"0x{v:X2}", c.RangeAt(at, 1));
        c.Bits("Bonding Flags", "smp.bonding", at, 0x03, v, (v & 3) == 1 ? "Bonding (1)" : (v & 3) == 0 ? "No Bonding (0)" : $"reserved ({v & 3})");
        c.Bits("MITM", "smp.mitm", at, 0x04, v);
        c.Bits("Secure Connections", "smp.sc", at, 0x08, v);
        c.Bits("Keypress", "smp.keypress.flag", at, 0x10, v);
        c.Bits("CT2", "smp.ct2", at, 0x20, v);
        tree.End();
    }

    private static void KeyDistribution(ref Cursor c, FieldTreeBuilder tree, string label, string abbrev)
    {
        if (!c.U8(label, abbrev, out var v, null, Fmt.Hex, show: false))
        {
            c.Short(label, 1);
            return;
        }

        var at = c.Position - 1;
        tree.Begin(label, abbrev, FieldValue.OfUInt(v), $"0x{v:X2}", c.RangeAt(at, 1));
        c.Bits("EncKey", abbrev + ".enc", at, 0x01, v);
        c.Bits("IdKey", abbrev + ".id", at, 0x02, v);
        c.Bits("SignKey", abbrev + ".sign", at, 0x04, v);
        c.Bits("LinkKey", abbrev + ".link", at, 0x08, v);
        tree.End();
    }
}
