// Dissector of the original 2.4 GHz handsets of the MK4.0 and the SCM8 (native XN297L frames, not advertising data).
//
// Both handsets send two kinds of frames: a bind frame on one fixed channel and the control frames while hopping over four
// channels. A frame is recognised by the address (the first byte is the handset identity, the other four are common to all
// handsets of the device and phase) together with the payload length. Frame layer, scrambler and CRC are handled by the
// frame dissector of the core; this class only interprets the payload. Which stick or button belongs to which channel of
// the MK4.0 handset is not determined by the documentation, so its channels are shown as CH1 to CH6.

using System.Globalization;
using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Heuristic dissector of MK4.0 and SCM8 handset frames.
/// </summary>
public sealed class XnHandsetDissector : IHeuristicDissector
{
    private enum Phase { Bind, Control }

    // One handset family: the four common address bytes (TX_ADDR order, after the identity byte) and payload length per phase.
    private sealed record Device(string Name, string Abbrev, byte[] BindSuffix, int BindLength, byte[] ControlSuffix, int ControlLength);

    private static readonly Device Mk4 = new("MK4.0 handset", "mk4remote", [0x03, 0x4B, 0x44, 0x48], 5, [0x6C, 0xDB, 0x6E, 0x0E], 8);

    private static readonly Device Scm8 = new("SCM8 handset", "scm8remote", [0x83, 0x4A, 0x58, 0x34], 3, [0x8C, 0x54, 0x56, 0x90], 8);

    private static readonly Device[] Devices = [Mk4, Scm8];

    // Button bit of the B6 byte of the SCM8 handset per port E..H: button 1 and button 2 (documented order of pressing).
    private static readonly (string Port, int Bit1, int Bit2)[] ButtonPorts = [("E", 0, 1), ("F", 3, 2), ("G", 4, 5), ("H", 7, 6)];

    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("vendor.xn-handsets", "MK4.0 / SCM8 handset (XN297L)");

    /// <inheritdoc />
    public Confidence Probe(in DissectInput input)
    {
        var match = Find(input.Context.Xn, out _, out _);
        return match ? (input.Context.CrcOk ? Confidence.Strong : Confidence.Weak) : Confidence.None;
    }

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var xn = input.Context.Xn!;
        Find(xn, out var device, out var phase);
        var d = device!;
        var p = xn.Payload;
        var (buffer, start) = (input.Buffer, input.Offset); // locals: the input parameter cannot be captured
        ByteRange R(int offset, int length) => new(buffer, start + offset, length);
        var id = Convert.ToHexString(p.AsSpan(0, 2));
        tree.AddProtocol(d.Abbrev);
        tree.Begin(d.Name, d.Abbrev, default, null, R(0, p.Length));
        tree.Add("Phase", d.Abbrev + ".phase", FieldValue.OfText(phase.ToString().ToLowerInvariant()), phase == Phase.Bind ? "bind" : "control", null, 0, NodeFlags.Generated);
        tree.Add("Identity byte", d.Abbrev + ".identity", FieldValue.OfUInt(xn.Address[0]), $"0x{xn.Address[0]:X2} (first address byte)", null, 0, NodeFlags.Generated);
        tree.Add("Handset ID", d.Abbrev + ".id", FieldValue.OfText(id), id, R(0, 2));
        var detail = phase == Phase.Bind ? Bind(tree, d, p, R) : d == Mk4 ? Mk4Control(tree, p, R) : Scm8Control(tree, p, R);
        tree.SetSummary($"{d.Name} - {(phase == Phase.Bind ? "Bind" : "Control")} id {id.ToLowerInvariant()}{detail}");
        tree.End();
        return DissectResult.Done;
    }

    /// <summary>
    /// Names of all fields this dissector can add (for the display filter).
    /// </summary>
    public static IEnumerable<string> FieldNames()
    {
        string[] common = ["", ".phase", ".identity", ".id", ".constant"];
        foreach (var device in Devices)
        {
            foreach (var suffix in common)
            {
                yield return device.Abbrev + suffix;
            }
        }

        for (var i = 1; i <= 6; i++)
        {
            yield return $"mk4remote.ch{i}";
        }

        foreach (var suffix in new[] { ".stick.a", ".stick.b", ".stick.c", ".stick.d", ".buttons", ".toggles" })
        {
            yield return "scm8remote" + suffix;
        }
    }

    // Recognises the address suffix and payload length of a device; the bind and control prefixes differ per device.
    private static bool Find(XnInfo? xn, out Device? device, out Phase phase)
    {
        (device, phase) = (null, Phase.Bind);
        if (xn is null || xn.Address.Length != 5)
        {
            return false;
        }

        var suffix = xn.Address.AsSpan(1);
        foreach (var candidate in Devices)
        {
            if (suffix.SequenceEqual(candidate.BindSuffix) && xn.Payload.Length == candidate.BindLength && xn.Payload[^1] == 0)
            {
                (device, phase) = (candidate, Phase.Bind);
                return true;
            }

            if (suffix.SequenceEqual(candidate.ControlSuffix) && xn.Payload.Length == candidate.ControlLength)
            {
                (device, phase) = (candidate, Phase.Control);
                return true;
            }
        }

        return false;
    }

    // The bind telegram holds only the ID and constant zero bytes.
    private static string Bind(FieldTreeBuilder tree, Device d, byte[] p, Func<int, int, ByteRange> range)
    {
        tree.Add("Constant", d.Abbrev + ".constant", FieldValue.OfBytes(p.AsMemory(2)), Convert.ToHexString(p.AsSpan(2)), range(2, p.Length - 2));
        return "";
    }

    // MK4.0 control: six full-byte channels, 0x80 is neutral; which stick or button each belongs to is not documented.
    private static string Mk4Control(FieldTreeBuilder tree, byte[] p, Func<int, int, ByteRange> range)
    {
        var parts = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            var offset = p[2 + i] - 0x80;
            tree.Add($"CH{i + 1}", $"mk4remote.ch{i + 1}", FieldValue.OfInt(offset), $"{Signed(offset)} (0x{p[2 + i]:X2})", range(2 + i, 1));
            parts.Add($"CH{i + 1}={Signed(offset)}");
        }

        return " " + string.Join(' ', parts);
    }

    // SCM8 control: four stick channels A..D (0x80 neutral), button bits for ports E..H, four toggle bits for ports A..D.
    private static string Scm8Control(FieldTreeBuilder tree, byte[] p, Func<int, int, ByteRange> range)
    {
        var parts = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var port = (char)('A' + i);
            var offset = p[2 + i] - 0x80;
            tree.Add($"Stick {port}", $"scm8remote.stick.{char.ToLowerInvariant(port)}", FieldValue.OfInt(offset), $"{Signed(offset)} (0x{p[2 + i]:X2})", range(2 + i, 1));
            parts.Add($"{port}={Signed(offset)}");
        }

        var held = ButtonPorts.SelectMany(b => new[] { (b.Port + "1", b.Bit1), (b.Port + "2", b.Bit2) }).Where(b => (p[6] & (1 << b.Item2)) != 0).Select(b => b.Item1).ToArray();
        var buttons = held.Length == 0 ? "none" : string.Join('+', held);
        tree.Add("Buttons (ports E to H)", "scm8remote.buttons", FieldValue.OfUInt(p[6]), $"0x{p[6]:X2}: {buttons}", range(6, 1));
        tree.Add("Toggle bits (ports A to D)", "scm8remote.toggles", FieldValue.OfUInt(p[7]), $"0x{p[7]:X2} (each bit toggles the direction of one port in the receiver)", range(7, 1));
        parts.Add($"buttons={buttons}");
        parts.Add($"toggles=0x{p[7]:X2}");
        return " " + string.Join(' ', parts);
    }

    private static string Signed(int value) => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);
}
