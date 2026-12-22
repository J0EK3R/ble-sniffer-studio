// LL control PDUs: the opcode and the parameters of each opcode (Core Spec Vol 6 Part B 2.4.2).
// The layouts are table driven; the byte layouts were compared with an independent controller implementation.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Dissects the payload of an LL control PDU.
/// </summary>
internal static class LlControl
{
    // One parameter: label, filter name, width in bytes (1, 2 or more = raw bytes), optional unit and name table.
    private sealed record Param(string Label, string Abbrev, int Width, string? Unit = null, double Scale = 1, Func<int, string?>? Names = null);

    private static Param Err(string abbrev = "error") => new("Error Code", $"ll.{abbrev}", 1, null, 1, BleNames.LlError);

    private static Param Interval(string abbrev) => new("Interval", $"ll.{abbrev}", 2, "ms", 1.25);

    private static readonly Dictionary<int, Param[]> Layouts = new()
    {
        [0x00] = [new("Window Size", "ll.winsize", 1, "ms", 1.25), new("Window Offset", "ll.winoffset", 2, "ms", 1.25), Interval("interval"),
            new("Latency", "ll.latency", 2), new("Timeout", "ll.timeout", 2, "ms", 10), new("Instant", "ll.instant", 2)],
        [0x01] = [new("Channel Map", "ll.chmap", 5), new("Instant", "ll.instant", 2)],
        [0x02] = [Err()],
        [0x03] = [new("Rand", "ll.rand", 8), new("EDIV", "ll.ediv", 2), new("SKDm", "ll.skdm", 8), new("IVm", "ll.ivm", 4)],
        [0x04] = [new("SKDs", "ll.skds", 8), new("IVs", "ll.ivs", 4)],
        [0x07] = [new("Unknown Type", "ll.unknowntype", 1, null, 1, BleNames.LlOpcode)],
        [0x08] = [new("Feature Set", "ll.features", 8)],
        [0x09] = [new("Feature Set", "ll.features", 8)],
        [0x0C] = [new("Version", "ll.version", 1, null, 1, BleNames.CoreVersion), new("Company ID", "ll.company", 2, null, 1, BleNames.Company),
            new("Subversion", "ll.subversion", 2)],
        [0x0D] = [Err()],
        [0x0E] = [new("Feature Set", "ll.features", 8)],
        [0x0F] = ConnParams(),
        [0x10] = ConnParams(),
        [0x11] = [new("Rejected Opcode", "ll.rejectopcode", 1, null, 1, BleNames.LlOpcode), Err()],
        [0x14] = LengthParams(),
        [0x15] = LengthParams(),
        [0x16] = [new("TX PHYs", "ll.txphys", 1), new("RX PHYs", "ll.rxphys", 1)],
        [0x17] = [new("TX PHYs", "ll.txphys", 1), new("RX PHYs", "ll.rxphys", 1)],
        [0x18] = [new("Central to Peripheral PHY", "ll.mtosphy", 1), new("Peripheral to Central PHY", "ll.stomphy", 1), new("Instant", "ll.instant", 2)],
        [0x19] = [new("PHYs", "ll.phys", 1), new("Min Used Channels", "ll.minchannels", 1)],
    };

    // Opcodes that carry no parameters at all: extra bytes after them are really malformed.
    private static readonly HashSet<int> NoParameters = [0x05, 0x06, 0x0A, 0x0B, 0x12, 0x13];

    private static Param[] ConnParams() =>
    [
        new("Interval Min", "ll.intervalmin", 2, "ms", 1.25), new("Interval Max", "ll.intervalmax", 2, "ms", 1.25), new("Latency", "ll.latency", 2),
        new("Timeout", "ll.timeout", 2, "ms", 10), new("Preferred Periodicity", "ll.periodicity", 1), new("Reference Connection Event Count", "ll.refevent", 2),
        new("Offset 0", "ll.offset0", 2), new("Offset 1", "ll.offset1", 2), new("Offset 2", "ll.offset2", 2), new("Offset 3", "ll.offset3", 2),
        new("Offset 4", "ll.offset4", 2), new("Offset 5", "ll.offset5", 2),
    ];

    private static Param[] LengthParams() =>
    [
        new("Max RX Octets", "ll.maxrxoctets", 2), new("Max RX Time", "ll.maxrxtime", 2, "us"), new("Max TX Octets", "ll.maxtxoctets", 2),
        new("Max TX Time", "ll.maxtxtime", 2, "us"),
    ];

    /// <summary>
    /// Reads opcode and parameters from the cursor (positioned at the opcode) and returns the summary text.
    /// </summary>
    public static string Dissect(ref Cursor c, FieldTreeBuilder tree)
    {
        if (!c.U8("Opcode", "ll.opcode", out var opcode, BleNames.LlOpcode))
        {
            tree.Truncated("LL control PDU without an opcode");
            return "LL control (no opcode)";
        }

        var name = BleNames.LlOpcode(opcode) ?? $"LL opcode 0x{opcode:X2}";
        if (opcode is 0x02 or 0x0D && c.Remaining > 0)
        {
            var code = c.Rest[0]; // terminate and reject carry a reason that belongs in the summary
            name += $" ({BleNames.LlError(code) ?? "0x" + code.ToString("X2")})";
        }

        if (Layouts.TryGetValue(opcode, out var layout))
        {
            foreach (var p in layout)
            {
                if (!Read(ref c, p))
                {
                    c.Short(p.Label, p.Width);
                    break;
                }
            }
        }

        if (c.Remaining > 0 && !Layouts.ContainsKey(opcode) && !NoParameters.Contains(opcode))
        {
            c.Leftover("Parameters (not decoded)"); // an opcode without a known layout: not an error, just not decoded
        }
        else if (c.Remaining > 0)
        {
            tree.Malformed($"{c.Remaining} unexpected byte(s) after the parameters", c.RestRange);
            c.Skip(c.Remaining);
        }

        return name;
    }

    private static bool Read(ref Cursor c, Param p) => p.Width switch
    {
        1 => c.U8(p.Label, p.Abbrev, out _, p.Names, Fmt.Hex),
        2 => c.U16(p.Label, p.Abbrev, out _, p.Names, Fmt.Hex, p.Unit, p.Scale),
        _ => c.Bytes(p.Width, p.Label, p.Abbrev, out _),
    };
}
