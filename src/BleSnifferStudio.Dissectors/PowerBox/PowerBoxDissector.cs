// Dissector of the PowerBox controllers (A series and battery module).
//
// 8 byte datagrams like the JIE-STAR hubs, but with their own frame shapes: manufacturer data with company id 0xFF00,
// or a TX power level AD followed by a "16-bit service UUID list" AD. Command 0xA4 connects, 0x40 drives four channels.

using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Heuristic dissector of PowerBox advertising datagrams.
/// </summary>
public sealed class PowerBoxDissector : VendorDissector
{
    private static readonly VendorVariant[] AllVariants =
    [
        new("manufacturer data (company 0xFF00)", 25, [new(3, [0x15, 0xff, 0x00, 0xff]), new(7, [0x6d, 0xb6, 0x43, 0xcf, 0x7e, 0x8f, 0x47])], 7, 15, 0x25, 0, -1, [], [8]),
        new("TX power level + 16-bit service UUID list", 28,
            [new(3, [0x02, 0x0a]), new(6, [0x15, 0x03]), new(8, [0xf9, 0x08, 0x49, 0x22, 0x47, 0xba, 0xc4, 0xbc])], 8, 13, 0x25, 0, -1, [], [8]),
    ];

    /// <summary>
    /// Creates the dissector.
    /// </summary>
    public PowerBoxDissector()
        : base(new DissectorInfo("vendor.powerbox", "PowerBox advertising"), "powerbox", "PowerBox advertising payload")
    {
    }

    /// <inheritdoc />
    protected override IReadOnlyList<VendorVariant> Variants => AllVariants;

    /// <inheritdoc />
    protected override DatagramKind Classify(VendorVariant variant, byte[] datagram) => datagram[0] switch
    {
        0xa4 => new DatagramKind("PowerBox", "Connect", false),
        0x40 => new DatagramKind("PowerBox", "Command", true, ChannelLayout.Nibbles4),
        var other => new DatagramKind("Unknown", $"unknown - 0x{other:x2}", false),
    };

    /// <inheritdoc />
    protected override string Detail(DatagramKind kind, byte[] datagram) =>
        kind.Manufacturer == "Unknown" ? "" : " " + Describe(datagram, kind.IsCommand);
}
