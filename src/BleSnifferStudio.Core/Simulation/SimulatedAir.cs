// The radio environment of the simulated dongles: one transmission is heard by every dongle that listens for it.
//
// A packet sent on an advertising channel reaches the running BLE dongles whose channel list contains it, an XN297L packet the
// running XN297L dongles. Every dongle stamps the packet with its own clock (offset and speed error), which is what makes the
// multi dongle clock alignment testable. Tests call the methods directly with a controlled air time; no timers are involved.

namespace BleSnifferStudio.Simulation;

/// <summary>
/// Delivers simulated transmissions to the simulated dongles that can hear them.
/// </summary>
/// <param name="dongles">The dongles in the room.</param>
public sealed class SimulatedAir(IReadOnlyList<SimulatedDongle> dongles)
{
    /// <summary>
    /// A BLE advertising packet on <paramref name="channel"/> at the air time <paramref name="airUs"/>. Returns the number of dongles that heard it.
    /// </summary>
    /// <param name="airUs">Air time in microseconds (each dongle converts it with its own clock).</param>
    /// <param name="channel">Advertising channel 37..39.</param>
    /// <param name="rssi">Signal strength (dBm).</param>
    /// <param name="hexData">Packet as the firmware prints it (access address first).</param>
    public int EmitBle(long airUs, int channel, int rssi, string hexData)
    {
        var heard = 0;
        foreach (var dongle in dongles.Where(d => d is { Running: true, Mode: "ble" } && d.AdvChannels.Contains(channel)))
        {
            dongle.EmitBle(dongle.DeviceTime(airUs), channel, rssi, 0x01, 0, hexData);
            heard++;
        }

        return heard;
    }

    /// <summary>
    /// An XN297L packet at the air time <paramref name="airUs"/>. Returns the number of dongles that heard it.
    /// </summary>
    public int EmitXn(long airUs, int channel, int rssi, byte[] txAddr, byte[] payload)
    {
        var heard = 0;
        foreach (var dongle in dongles.Where(d => d is { Running: true, Mode: "xn297l" }))
        {
            dongle.EmitXn(dongle.DeviceTime(airUs), channel, rssi, txAddr, payload);
            heard++;
        }

        return heard;
    }
}
