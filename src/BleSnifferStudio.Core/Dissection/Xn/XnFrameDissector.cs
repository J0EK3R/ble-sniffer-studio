// Frame layer dissector of an XN297L capture: channel, address, payload and CRC.
//
// The decoder has already removed scrambler, preamble and bit order; this dissector shows the result and hands the
// payload to the device protocols. Chain: table "frame" (key "xn") -> table "xn.payload" (key = address as hex, TX_ADDR
// order), where device protocols register heuristics that look at address and payload. The hex view shows the decoded
// frame (address, payload, CRC) in a derived buffer next to the bytes as captured.

using System.Globalization;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Dissector of one decoded XN297L frame.
/// </summary>
internal sealed class XnFrameDissector : IDissector
{
    /// <summary>
    /// Protocol abbreviation of the frame layer; a device protocol that recognises the payload replaces it as the frame's protocol.
    /// </summary>
    public const string Protocol = "xn297l";

    /// <inheritdoc />
    public DissectorInfo Info { get; } = new("xn.frame", "XN297L frame");

    /// <inheritdoc />
    public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree)
    {
        var xn = input.Context.Xn!;
        var address = Convert.ToHexString(xn.Address);
        tree.AddProtocol(Protocol);
        tree.SetSummary($"XN297L {xn.Address.Length} byte address {address}, payload {xn.Payload.Length} bytes");
        tree.Begin("XN297L frame", "xn", default, null, new ByteRange(input.Buffer, input.Offset, input.Length));
        if (input.Context.Channel is { } channel)
        {
            tree.Add("Frequency", "xn.frequency", FieldValue.OfUInt((ulong)(2400 + channel)), $"{2400 + channel} MHz (channel {channel})", null, 0, NodeFlags.Generated);
        }

        if (input.Context.Rssi is { } rssi)
        {
            tree.Add("RSSI", "xn.rssi", FieldValue.OfInt(rssi), $"{rssi} dBm", null, 0, NodeFlags.Generated);
        }

        // the decoded frame: address, payload, CRC (the bytes as the transmitter wrote them)
        var buffer = tree.AddBuffer("Decoded frame", [.. xn.Address, .. xn.Payload]);
        var payloadStart = xn.Address.Length;
        tree.Add("Address (TX_ADDR order)", "xn.addr", FieldValue.OfText(address), address, new ByteRange(buffer, 0, payloadStart));
        tree.Add("Payload length", "xn.plen", FieldValue.OfUInt((ulong)xn.Payload.Length), xn.Payload.Length.ToString(CultureInfo.InvariantCulture), null, 0, NodeFlags.Generated);
        tree.Add("Payload", "xn.payload", FieldValue.OfBytes(xn.Payload), Convert.ToHexString(xn.Payload), new ByteRange(buffer, payloadStart, xn.Payload.Length));
        var crcText = input.Context.CrcOk ? $"0x{xn.CrcCalc:X4} (correct)" : $"mismatch (computed 0x{xn.CrcCalc:X4})";
        tree.Add("CRC16", "xn.crc", FieldValue.OfUInt((ulong)xn.CrcCalc), crcText, null, 0, input.Context.CrcOk ? NodeFlags.None : NodeFlags.Warning);
        tree.End();
        return new DissectResult(xn.Payload.Length > 0 ? new NextLayer("xn.payload", address, buffer, payloadStart, xn.Payload.Length) : null);
    }
}
