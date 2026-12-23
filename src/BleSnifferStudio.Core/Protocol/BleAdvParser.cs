// Bluetooth LE advertising / data channel PDU parsing (Core Spec Vol 6 Part B 2.3, 2.4).
// Port of ble_pdu.py of the Python bridge; only what the device list and the frame summary need is parsed.

using System.Text;

namespace BleSnifferStudio.Protocol;

/// <summary>
/// Parsed advertising channel PDU (members are null when not present in the packet).
/// </summary>
public sealed class AdvPdu
{
    /// <summary>
    /// PDU type, header byte 0 bits 3..0.
    /// </summary>
    public int PduType { get; init; }

    /// <summary>
    /// Address type bit of the first address (1 = random).
    /// </summary>
    public int TxAdd { get; init; }

    /// <summary>
    /// Address type bit of the second address.
    /// </summary>
    public int RxAdd { get; init; }

    /// <summary>
    /// Channel selection algorithm #2 bit.
    /// </summary>
    public int ChSel { get; init; }

    /// <summary>
    /// Length field of the header.
    /// </summary>
    public int Length { get; init; }

    /// <summary>
    /// Advertiser address "AA:BB:CC:DD:EE:FF" in display order.
    /// </summary>
    public string? AdvAddr { get; set; }

    /// <summary>
    /// ScanA / InitA / TargetA of scan requests, connect requests and directed PDUs.
    /// </summary>
    public string? TargetAddr { get; set; }

    /// <summary>
    /// Device name from the advertising data.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// True for PDUs a central can connect to.
    /// </summary>
    public bool Connectable { get; set; }

    /// <summary>
    /// PDU payload (without header).
    /// </summary>
    public byte[] Payload { get; init; } = [];

    /// <summary>
    /// Readable PDU type name, e.g. <c>ADV_IND</c>, or <c>TYPE_F</c> for unknown types.
    /// </summary>
    public string TypeName => BleAdvParser.PduNames.TryGetValue(PduType, out var n) ? n : $"TYPE_{PduType:X}";
}

/// <summary>
/// Stateless parsers for BLE link layer packets.
/// </summary>
public static class BleAdvParser
{
    /// <summary>
    /// Advertising PDU type ADV_IND.
    /// </summary>
    public const int AdvInd = 0x0;

    /// <summary>
    /// Length of the access address in bytes.
    /// </summary>
    public const int AaLen = 4;

    /// <summary>
    /// Length of the PDU header in bytes.
    /// </summary>
    public const int HeaderLen = 2;

    /// <summary>
    /// Length of the CRC in bytes.
    /// </summary>
    public const int CrcLen = 3;

    private const int AdvDirectInd = 0x1, AdvNonconnInd = 0x2, ScanReq = 0x3, ScanRsp = 0x4, ConnectInd = 0x5,
        AdvScanInd = 0x6, AdvExtInd = 0x7, AuxConnectRsp = 0x8;

    private const int LlidCont = 1, LlidStart = 2, LlidControl = 3;
    private const int DataMd = 0x10;
    private const int AdCompleteName = 0x09, AdShortName = 0x08;

    /// <summary>
    /// Names of the advertising PDU types.
    /// </summary>
    public static readonly IReadOnlyDictionary<int, string> PduNames = new Dictionary<int, string>
    {
        [AdvInd] = "ADV_IND", [AdvDirectInd] = "ADV_DIRECT_IND", [AdvNonconnInd] = "ADV_NONCONN_IND",
        [ScanReq] = "SCAN_REQ", [ScanRsp] = "SCAN_RSP", [ConnectInd] = "CONNECT_IND",
        [AdvScanInd] = "ADV_SCAN_IND", [AdvExtInd] = "ADV_EXT_IND", [AuxConnectRsp] = "AUX_CONNECT_RSP",
    };

    private static readonly IReadOnlyDictionary<int, string> LlControlNames = new Dictionary<int, string>
    {
        [0x00] = "LL_CONNECTION_UPDATE_IND", [0x01] = "LL_CHANNEL_MAP_IND", [0x02] = "LL_TERMINATE_IND",
        [0x03] = "LL_ENC_REQ", [0x04] = "LL_ENC_RSP", [0x05] = "LL_START_ENC_REQ", [0x06] = "LL_START_ENC_RSP",
        [0x07] = "LL_UNKNOWN_RSP", [0x08] = "LL_FEATURE_REQ", [0x09] = "LL_FEATURE_RSP",
        [0x0A] = "LL_PAUSE_ENC_REQ", [0x0B] = "LL_PAUSE_ENC_RSP", [0x0C] = "LL_VERSION_IND",
        [0x0D] = "LL_REJECT_IND", [0x0E] = "LL_SLAVE_FEATURE_REQ", [0x0F] = "LL_CONNECTION_PARAM_REQ",
        [0x10] = "LL_CONNECTION_PARAM_RSP", [0x11] = "LL_REJECT_EXT_IND", [0x12] = "LL_PING_REQ",
        [0x13] = "LL_PING_RSP", [0x14] = "LL_LENGTH_REQ", [0x15] = "LL_LENGTH_RSP", [0x16] = "LL_PHY_REQ",
        [0x17] = "LL_PHY_RSP", [0x18] = "LL_PHY_UPDATE_IND", [0x19] = "LL_MIN_USED_CHANNELS_IND",
    };

    /// <summary>
    /// Name of an LL control opcode (<c>LL_TERMINATE_IND</c>), or null for an unknown opcode.
    /// </summary>
    public static string? LlControlName(int opcode) => LlControlNames.GetValueOrDefault(opcode);

    /// <summary>
    /// Formats a 6 byte over-the-air address (LSB first) as AA:BB:CC:DD:EE:FF.
    /// </summary>
    public static string FormatAddress(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(17);
        for (var i = raw.Length - 1; i >= 0; i--)
        {
            if (sb.Length > 0)
            {
                sb.Append(':');
            }

            sb.Append(raw[i].ToString("X2"));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Returns the device name found in a sequence of AD structures, or null.
    /// The complete name wins over the shortened one; malformed structures end the search.
    /// </summary>
    public static string? ParseAdName(ReadOnlySpan<byte> ad)
    {
        string? shortName = null;
        var pos = 0;
        while (pos < ad.Length)
        {
            int length = ad[pos];
            if (length == 0 || pos + 1 + length > ad.Length)
            {
                break; // padding or truncated structure
            }

            var type = ad[pos + 1];
            var value = ad.Slice(pos + 2, length - 1);
            if (type == AdCompleteName)
            {
                return Encoding.UTF8.GetString(value);
            }

            if (type == AdShortName && shortName == null)
            {
                shortName = Encoding.UTF8.GetString(value);
            }

            pos += 1 + length;
        }

        return shortName;
    }

    /// <summary>
    /// AdvA of an ADV_EXT_IND (extended header flag bit 0), or null.
    /// </summary>
    private static string? ParseExtAdvAddr(byte[] payload)
    {
        if (payload.Length < 2)
        {
            return null;
        }

        var extLen = payload[0] & 0x3F;
        if (extLen < 7 || payload.Length < 1 + extLen || (payload[1] & 0x01) == 0)
        {
            return null;
        }

        return FormatAddress(payload.AsSpan(2, 6));
    }

    /// <summary>
    /// Parses an LL packet (access address + header + payload + CRC) of an advertising channel.
    /// Returns null if the packet is too short or the length field does not match the packet size.
    /// </summary>
    public static AdvPdu? ParseAdvPacket(byte[] packet)
    {
        if (packet.Length < AaLen + HeaderLen + CrcLen)
        {
            return null;
        }

        var pdu = packet.AsSpan(AaLen, packet.Length - AaLen - CrcLen);
        int length = pdu[1];
        if (pdu.Length != HeaderLen + length)
        {
            return null;
        }

        var type = pdu[0] & 0x0F;
        var payload = pdu[HeaderLen..].ToArray();
        var result = new AdvPdu
        {
            PduType = type,
            ChSel = (pdu[0] >> 5) & 1,
            TxAdd = (pdu[0] >> 6) & 1,
            RxAdd = (pdu[0] >> 7) & 1,
            Length = length,
            Payload = payload,
        };

        var isAdvertiser = type is AdvInd or AdvDirectInd or AdvNonconnInd or ScanRsp or AdvScanInd;
        if (isAdvertiser && payload.Length >= 6)
        {
            result.AdvAddr = FormatAddress(payload.AsSpan(0, 6));
            if (type == AdvDirectInd && payload.Length >= 12)
            {
                result.TargetAddr = FormatAddress(payload.AsSpan(6, 6));
            }
            else if (type is AdvInd or AdvNonconnInd or AdvScanInd or ScanRsp)
            {
                result.Name = ParseAdName(payload.AsSpan(6));
            }

            result.Connectable = type is AdvInd or AdvDirectInd;
        }
        else if (type is ScanReq or ConnectInd && payload.Length >= 12)
        {
            // ScanA/InitA first, then AdvA: the "device" of such a PDU is the advertiser
            result.TargetAddr = FormatAddress(payload.AsSpan(0, 6));
            result.AdvAddr = FormatAddress(payload.AsSpan(6, 6));
        }
        else if (type == AdvExtInd)
        {
            result.AdvAddr = ParseExtAdvAddr(payload);
        }

        return result;
    }

    /// <summary>
    /// Short description of a data channel LL packet, e.g. "LL control LL_TERMINATE_IND".
    /// </summary>
    public static string DescribeDataPdu(byte[] packet)
    {
        if (packet.Length < AaLen + HeaderLen + CrcLen)
        {
            return "?";
        }

        var pdu = packet.AsSpan(AaLen, packet.Length - AaLen - CrcLen);
        var llid = pdu[0] & 0x03;
        int length = pdu[1];
        var payload = pdu[HeaderLen..];
        var md = (pdu[0] & DataMd) != 0 ? " MD" : "";
        if (llid == LlidControl && payload.Length > 0)
        {
            var opcode = payload[0];
            var name = LlControlNames.TryGetValue(opcode, out var n) ? n : $"opcode 0x{opcode:X2}";
            return $"LL control {name}{md}";
        }

        if (llid == LlidControl)
        {
            return $"LL control{md}";
        }

        if (llid == LlidCont && length == 0)
        {
            return $"LL empty PDU{md}";
        }

        var kind = llid switch { LlidCont => "continuation", LlidStart => "start/complete", _ => "reserved" };
        return $"LL data ({kind}) {length} bytes{md}";
    }
}
