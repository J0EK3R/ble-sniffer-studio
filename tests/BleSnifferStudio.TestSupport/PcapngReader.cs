// A tiny pcapng reader for tests: block list with interfaces (link type, name, description) and packets (interface, comment).

using System.Buffers.Binary;
using System.Text;

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// One interface description block.
/// </summary>
/// <param name="LinkType">pcap link type.</param>
/// <param name="Name">if_name.</param>
/// <param name="Description">if_description (empty when absent).</param>
public sealed record PcapngInterface(int LinkType, string Name, string Description);

/// <summary>
/// One enhanced packet block.
/// </summary>
/// <param name="Interface">Interface id.</param>
/// <param name="Length">Captured length.</param>
/// <param name="Comment">opt_comment (empty when absent).</param>
/// <param name="Position">Index of the block in the file (to check the order of interfaces and packets).</param>
public sealed record PcapngPacket(int Interface, int Length, string Comment, int Position);

/// <summary>
/// Parsed pcapng file.
/// </summary>
public sealed class PcapngReader
{
    private PcapngReader()
    {
    }

    /// <summary>Interfaces in file order.</summary>
    public List<PcapngInterface> Interfaces { get; } = [];

    /// <summary>Position (block index) of every interface description block.</summary>
    public List<int> InterfacePositions { get; } = [];

    /// <summary>Packets in file order.</summary>
    public List<PcapngPacket> Packets { get; } = [];

    /// <summary>
    /// Reads a file; it may still be open for writing by the application (shared access).
    /// </summary>
    public static PcapngReader Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Parse(memory.ToArray());
    }

    /// <summary>
    /// Parses the bytes of a pcapng file.
    /// </summary>
    public static PcapngReader Parse(byte[] data)
    {
        var reader = new PcapngReader();
        var offset = 0;
        var index = 0;
        while (offset + 12 <= data.Length)
        {
            var type = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
            var total = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4));
            var body = data.AsSpan(offset + 8, total - 12);
            if (type == 1)
            {
                reader.Interfaces.Add(new PcapngInterface(BinaryPrimitives.ReadUInt16LittleEndian(body), Option(body[8..], 2), Option(body[8..], 3)));
                reader.InterfacePositions.Add(index);
            }
            else if (type == 6)
            {
                var captured = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[12..]);
                var optionsAt = 20 + ((captured + 3) & ~3);
                reader.Packets.Add(new PcapngPacket((int)BinaryPrimitives.ReadUInt32LittleEndian(body), captured,
                    optionsAt < body.Length ? Option(body[optionsAt..], 1) : "", index));
            }

            offset += total;
            index++;
        }

        return reader;
    }

    // The text of option <code> in an option list, or "".
    private static string Option(ReadOnlySpan<byte> options, int code)
    {
        var at = 0;
        while (at + 4 <= options.Length)
        {
            var c = BinaryPrimitives.ReadUInt16LittleEndian(options[at..]);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(options[(at + 2)..]);
            if (c == 0)
            {
                break;
            }

            if (c == code)
            {
                return Encoding.UTF8.GetString(options.Slice(at + 4, length));
            }

            at += 4 + ((length + 3) & ~3);
        }

        return "";
    }
}
