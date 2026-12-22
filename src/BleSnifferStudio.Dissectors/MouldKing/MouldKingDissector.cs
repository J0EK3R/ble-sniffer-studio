// Dissector of the MouldKing controller family (including the JIE-STAR hubs that share the payload format).
//
// The controllers send 8 or 10 byte datagrams (command, 2 byte device id, data, end byte) inside the advertising data.
// The command byte tells device family and kind of datagram. Frame shapes: manufacturer data, or - for senders that
// cannot set manufacturer data - an AD structure of type "16-bit service UUID list" carrying the same payload.
// The three identifiers per shape select a device slot; they also name the slot of JIE-STAR 4CH hubs.

using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// Heuristic dissector of MouldKing and JIE-STAR advertising datagrams.
/// </summary>
public sealed class MouldKingDissector : VendorDissector
{
    private const string ManufacturerData = "manufacturer data (company 0xFFF0)";
    private const string ServiceUuidList = "16-bit service UUID list";

    // First obfuscated bytes (header and seed) of the three device slots, per frame shape.
    private static readonly byte[][] ShapeAIdentifiers =
    [
        [0x6d, 0xb6, 0x43, 0xcf, 0x7e, 0x8f, 0x47, 0x11],
        [0xee, 0x1b, 0xc8, 0x46, 0x3e, 0x3d, 0xfb, 0xd2],
        [0x6f, 0x7f, 0xb1, 0xc1, 0x01, 0x53, 0x6f, 0x6c],
    ];

    private static readonly byte[][] ShapeBIdentifiers =
    [
        [0xf9, 0x08, 0x49, 0x22, 0x47, 0xba, 0xc4, 0xbc],
        [0xc0, 0x3d, 0xca, 0x8f, 0xcc, 0x33, 0x84, 0x0e],
        [0xd7, 0x2e, 0x4b, 0xeb, 0xb5, 0xb4, 0xbb, 0x60],
    ];

    // Second whitening value per slot.
    private static readonly byte[] SlotCtx2 = [0x25, 0x26, 0x27];

    private static readonly VendorVariant[] AllVariants = BuildVariants();

    private static readonly Dictionary<byte, Row> Commands = new()
    {
        [0xaa] = new(8, "MouldKing", "MK2.0/MK3.0/MK4.0D/MK8.0 Connect", false),
        [0x66] = new(8, "MouldKing", "MK2.0/MK3.0/MK4.0D/MK8.0 Command", true),
        [0x77] = new(8, "MouldKing", "MK4.0D Command", true),
        [0xb1] = new(8, "MouldKing", "MK3.8 Connect", false),
        [0x81] = new(10, "MouldKing", "MK3.8 Command", true),
        [0xad] = new(8, "MouldKing", "MK4.0/MK5.0 Connect", false),
        [0x7d] = new(10, "MouldKing", "MK4.0/MK5.0 Command", true),
        [0x6d] = new(8, "MouldKing", "MK6.0 Connect", false),
        [0x61] = new(10, "MouldKing", "MK6.0[1] Command", true, ChannelLayout.Bytes6),
        [0x62] = new(10, "MouldKing", "MK6.0[2] Command", true, ChannelLayout.Bytes6),
        [0x63] = new(10, "MouldKing", "MK6.0[3] Command", true, ChannelLayout.Bytes6),
        [0x41] = new(8, "JIE-STAR", "JIE-STAR 8CH[1] Command", true, ChannelLayout.Nibbles8),
        [0x42] = new(8, "JIE-STAR", "JIE-STAR 8CH[2] Command", true, ChannelLayout.Nibbles8),
        [0x43] = new(8, "JIE-STAR", "JIE-STAR 8CH[3] Command", true, ChannelLayout.Nibbles8),
    };

    /// <summary>
    /// Creates the dissector.
    /// </summary>
    public MouldKingDissector()
        : base(new DissectorInfo("vendor.mouldking", "MouldKing / JIE-STAR advertising"), "mouldking", "MouldKing family advertising payload")
    {
    }

    /// <inheritdoc />
    protected override IReadOnlyList<VendorVariant> Variants => AllVariants;

    /// <inheritdoc />
    protected override DatagramKind Classify(VendorVariant variant, byte[] datagram)
    {
        var command = datagram[0];
        if (command == 0xa4 && datagram.Length == 8)
        {
            return JieStarConnect(variant, datagram);
        }

        if (command == 0x40 && datagram.Length == 8)
        {
            return new DatagramKind("JIE-STAR", FourChannel(variant) + " Command", true, ChannelLayout.Nibbles4);
        }

        if (Commands.TryGetValue(command, out var row) && row.Length == datagram.Length)
        {
            return new DatagramKind(row.Manufacturer, row.Name, row.IsCommand, row.Layout);
        }

        return new DatagramKind("Unknown", "Unknown", false);
    }

    /// <inheritdoc />
    protected override string Detail(DatagramKind kind, byte[] datagram) => " - " + Describe(datagram, kind.IsCommand);

    // The hub type of a JIE-STAR connect datagram is in its first data byte.
    private static DatagramKind JieStarConnect(VendorVariant variant, byte[] datagram) => datagram[3] switch
    {
        0x00 => new DatagramKind("JIE-STAR", "JIE-STAR 8CH Connect", false),
        0x80 => new DatagramKind("JIE-STAR", FourChannel(variant) + " Connect", false),
        _ => new DatagramKind("JIE-STAR", "JIE-STAR unknown", false),
    };

    private static string FourChannel(VendorVariant variant) => $"JIE-STAR 4CH[{variant.Slot}]";

    // Both frame shapes for the three device slots.
    private static VendorVariant[] BuildVariants()
    {
        var variants = new List<VendorVariant>();
        for (var slot = 0; slot < 3; slot++)
        {
            variants.Add(new VendorVariant(ManufacturerData, 31, [new(3, [0x1b, 0xff, 0xf0, 0xff]), new(7, ShapeAIdentifiers[slot])], 7, 15, SlotCtx2[slot], slot + 1,
                25, [0x13, 0x14], [8, 10]));
            variants.Add(new VendorVariant(ServiceUuidList, 31, [new(3, [0x1b, 0x03]), new(5, ShapeBIdentifiers[slot])], 5, 13, SlotCtx2[slot], slot + 1,
                23, [0x12, 0x13], [8, 10]));
        }

        return [.. variants];
    }

    // A row of the command table: datagram length it applies to and what it is.
    private sealed record Row(int Length, string Manufacturer, string Name, bool IsCommand, ChannelLayout Layout = ChannelLayout.None);
}
