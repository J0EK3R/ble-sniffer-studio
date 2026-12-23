// Capture file writers: pcapng (default) and classic pcap (port of pcapwriter.py).
//
// pcapng layout (little endian, every block is type, total length, body, total length; 4 byte aligned): Section
// Header Block, one Interface Description Block (if_tsresol = 6, microseconds) and one Enhanced Packet Block per
// frame. Markers become opt_comment of the next packet. Classic pcap has no comments.

using System.Buffers.Binary;
using System.Text;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;

namespace BleSnifferStudio.Recording;

/// <summary>
/// Common interface of the two file formats.
/// </summary>
public interface IPacketWriter
{
    /// <summary>
    /// Appends one packet; <paramref name="comment"/> is ignored by formats that cannot carry comments.
    /// </summary>
    /// <param name="tsUs">UTC epoch microseconds.</param>
    /// <param name="payload">Link layer record body (pseudo header + bytes).</param>
    /// <param name="comment">Marker text attached to the packet.</param>
    void WritePacket(long tsUs, byte[] payload, string? comment);
}

/// <summary>
/// A writer that can hold several interfaces (pcapng): one per capturing source and link type, added as they appear.
/// </summary>
public interface IMultiInterfaceWriter : IPacketWriter
{
    /// <summary>
    /// Adds an interface (written to the file at once, between the packets already there) and returns its id.
    /// </summary>
    /// <param name="linkType">pcap link type of the packets of this interface.</param>
    /// <param name="name">Interface name (the dongle id).</param>
    /// <param name="description">Free text (label, port, kind).</param>
    int AddInterface(int linkType, string name, string? description);

    /// <summary>
    /// Appends a packet to the interface <paramref name="interfaceId"/>.
    /// </summary>
    void WritePacket(int interfaceId, long tsUs, byte[] payload, string? comment);
}

/// <summary>
/// Builds the link layer record body of a frame.
/// </summary>
public static class FramePackets
{
    /// <summary>
    /// Record body for <paramref name="frame"/> (pseudo header + bytes), or null if it is not a packet.
    /// </summary>
    public static byte[]? Payload(Frame frame)
    {
        if (frame.Kind == FrameKinds.Ble)
        {
            var aa = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(frame.Data);
            var pduType = frame.Decoded.Str("dir") switch
            {
                "S->M" => BlePhdr.PduDataS2M,
                "M->S" => BlePhdr.PduDataM2S,
                _ => BlePhdr.PduAdvOrData,
            };
            var phy = frame.Phy switch { 2 => BlePhdr.Phy2M, 3 or 4 => BlePhdr.PhyCoded, _ => BlePhdr.Phy1M };
            var header = BlePhdr.Build(frame.Channel ?? 0, frame.Rssi ?? 0, aa, frame.CrcOk == true, phy, pduType);
            return [.. header, .. frame.Data];
        }

        if (frame.Kind == FrameKinds.Xn)
        {
            var header = Xn297l.PseudoHeader(frame.Ctx ?? new DecodeContext(), frame.Channel ?? 0, frame.Rssi ?? 0, frame.DevUs);
            return [.. header, .. frame.Data];
        }

        return null;
    }
}

/// <summary>
/// Writes a pcapng stream.
/// </summary>
public sealed class PcapngWriter : IMultiInterfaceWriter
{
    private const uint Shb = 0x0A0D0D0A, Idb = 1, Epb = 6;
    private const ushort OptEnd = 0, OptComment = 1, ShbUserAppl = 4, IfName = 2, IfDescription = 3, IfTsResol = 9;
    private readonly Stream _out;
    private int _interfaces;

    /// <summary>
    /// Writes the section and interface header blocks.
    /// </summary>
    /// <param name="output">Destination stream.</param>
    /// <param name="linkType">pcap link type of the whole file.</param>
    /// <param name="application">Name stored as the capturing application and interface name.</param>
    public PcapngWriter(Stream output, int linkType, string application = StudioInfo.Name)
        : this(output, application)
    {
        AddInterface(linkType, application, null);
    }

    /// <summary>
    /// Writes the section header block only; the interfaces are added with <see cref="AddInterface"/> when their first packet comes.
    /// </summary>
    /// <param name="output">Destination stream.</param>
    /// <param name="application">Name stored as the capturing application.</param>
    public PcapngWriter(Stream output, string application)
    {
        _out = output;
        var shbBody = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(shbBody, 0x1A2B3C4D);
        BinaryPrimitives.WriteUInt16LittleEndian(shbBody.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(shbBody.AsSpan(6), 0);
        BinaryPrimitives.WriteInt64LittleEndian(shbBody.AsSpan(8), -1);
        _out.Write(Block(Shb, [.. shbBody, .. Option(ShbUserAppl, Encoding.UTF8.GetBytes(application)), .. Option(OptEnd, [])]));
    }

    /// <inheritdoc />
    public int AddInterface(int linkType, string name, string? description)
    {
        var idbBody = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(idbBody, (ushort)linkType);
        BinaryPrimitives.WriteUInt32LittleEndian(idbBody.AsSpan(4), 65535);
        byte[] describe = string.IsNullOrEmpty(description) ? [] : Option(IfDescription, Encoding.UTF8.GetBytes(description));
        _out.Write(Block(Idb, [.. idbBody, .. Option(IfName, Encoding.UTF8.GetBytes(name)), .. describe, .. Option(IfTsResol, [6]), .. Option(OptEnd, [])]));
        return _interfaces++;
    }

    private static byte[] Pad4(byte[] data) => [.. data, .. new byte[(4 - data.Length % 4) % 4]];

    private static byte[] Option(ushort code, byte[] value)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(header, code);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), (ushort)value.Length);
        return [.. header, .. Pad4(value)];
    }

    private static byte[] Block(uint type, byte[] body)
    {
        var total = 12 + body.Length;
        var result = new byte[total];
        BinaryPrimitives.WriteUInt32LittleEndian(result, type);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)total);
        body.CopyTo(result, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(total - 4), (uint)total);
        return result;
    }

    /// <inheritdoc />
    public void WritePacket(long tsUs, byte[] payload, string? comment) => WritePacket(0, tsUs, payload, comment);

    /// <inheritdoc />
    public void WritePacket(int interfaceId, long tsUs, byte[] payload, string? comment)
    {
        var head = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(head, (uint)interfaceId);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), (uint)(tsUs >> 32));
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), (uint)(tsUs & 0xFFFFFFFF));
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(16), (uint)payload.Length);
        var body = (byte[])[.. head, .. Pad4(payload)];
        if (!string.IsNullOrEmpty(comment))
        {
            body = [.. body, .. Option(OptComment, Encoding.UTF8.GetBytes(comment)), .. Option(OptEnd, [])];
        }

        _out.Write(Block(Epb, body));
    }
}

/// <summary>
/// Writes a classic pcap stream (microsecond timestamps, no comments).
/// </summary>
public sealed class PcapWriter : IPacketWriter
{
    private readonly Stream _out;

    /// <summary>
    /// Writes the global header.
    /// </summary>
    public PcapWriter(Stream output, int linkType)
    {
        _out = output;
        var header = new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0xA1B2C3D4);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), 65535);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), (uint)linkType);
        _out.Write(header);
    }

    /// <inheritdoc />
    public void WritePacket(long tsUs, byte[] payload, string? comment)
    {
        var header = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)(tsUs / 1_000_000));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)(tsUs % 1_000_000));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)payload.Length);
        _out.Write(header);
        _out.Write(payload);
    }
}
