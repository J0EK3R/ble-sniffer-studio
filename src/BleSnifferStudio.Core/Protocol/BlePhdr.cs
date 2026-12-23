// Pseudo header of LINKTYPE_BLUETOOTH_LE_LL_WITH_PHDR (DLT 256), port of ble_phdr.py.
// Every pcap record of a BLE capture starts with this 10 byte header, followed by the link layer packet.

using System.Buffers.Binary;

namespace BleSnifferStudio.Protocol;

/// <summary>
/// Builds the 10 byte pseudo header Wireshark's BLE dissector expects.
/// </summary>
public static class BlePhdr
{
    /// <summary>
    /// pcap link type of BLE link layer captures with pseudo header.
    /// </summary>
    public const int LinkType = 256;

    /// <summary>
    /// Access address of all advertising channel packets.
    /// </summary>
    public const uint AdvAccessAddress = 0x8E89BED6;

    /// <summary>
    /// Advertising or data channel, direction unspecified.
    /// </summary>
    public const int PduAdvOrData = 0;

    /// <summary>
    /// Data PDU, master to slave.
    /// </summary>
    public const int PduDataM2S = 2;

    /// <summary>
    /// Data PDU, slave to master.
    /// </summary>
    public const int PduDataS2M = 3;

    /// <summary>
    /// 1M PHY.
    /// </summary>
    public const int Phy1M = 0;

    /// <summary>
    /// 2M PHY.
    /// </summary>
    public const int Phy2M = 1;

    /// <summary>
    /// Coded PHY.
    /// </summary>
    public const int PhyCoded = 2;

    private const int FlagDewhitened = 0x0001, FlagSignalPowerValid = 0x0002, FlagRefAaValid = 0x0010,
        FlagCrcChecked = 0x0400, FlagCrcValid = 0x0800;

    private const int PduTypeShift = 7, PhyShift = 14;

    /// <summary>
    /// Maps a BLE channel index (0..39) to the RF channel number (frequency index).
    /// Advertising channels 37, 38, 39 map to 0, 12, 39; data channels 0..10 to 1..11 and 11..36 to 13..38.
    /// </summary>
    public static int RfChannel(int channelIndex)
    {
        if (channelIndex is < 0 or > 39)
        {
            throw new ArgumentOutOfRangeException(nameof(channelIndex), $"BLE channel index {channelIndex} out of range 0..39");
        }

        return channelIndex switch
        {
            37 => 0,
            38 => 12,
            39 => 39,
            <= 10 => channelIndex + 1,
            _ => channelIndex + 2,
        };
    }

    /// <summary>
    /// Builds the pseudo header of one captured packet.
    /// </summary>
    /// <param name="channelIndex">BLE channel index 0..39.</param>
    /// <param name="rssiDbm">Signal power, clamped to the int8 range.</param>
    /// <param name="accessAddress">Reference access address.</param>
    /// <param name="crcOk">Result of the hardware CRC check.</param>
    /// <param name="phy">PHY code (<see cref="Phy1M"/> ...).</param>
    /// <param name="pduType">PDU type code (<see cref="PduAdvOrData"/> ...).</param>
    public static byte[] Build(int channelIndex, int rssiDbm, uint accessAddress, bool crcOk, int phy, int pduType)
    {
        var flags = FlagDewhitened | FlagSignalPowerValid | FlagRefAaValid | FlagCrcChecked;
        if (crcOk)
        {
            flags |= FlagCrcValid;
        }

        flags |= (pduType & 0x7) << PduTypeShift;
        flags |= (phy & 0x3) << PhyShift;
        var result = new byte[10];
        result[0] = (byte)RfChannel(channelIndex);
        result[1] = (byte)(sbyte)Math.Clamp(rssiDbm, -128, 127);
        // result[2] noise power and result[3] access address offenses stay zero
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), accessAddress);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(8), (ushort)flags);
        return result;
    }
}
