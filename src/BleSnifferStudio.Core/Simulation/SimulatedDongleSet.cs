// Several simulated dongles behind one serial opener and one port list (--simulate-dongles N, multi dongle tests).
//
// Port names are SIM0, SIM1, ...; every dongle reports its own USB serial number (SIMSERIAL0, ...) and has its own clock
// offset and speed error, like real hardware. Dongle i is reached by the port SIM<i>.

using BleSnifferStudio.Link;

namespace BleSnifferStudio.Simulation;

/// <summary>
/// N simulated dongles.
/// </summary>
public sealed class SimulatedDongleSet : ISerialOpener
{
    /// <summary>
    /// Creates <paramref name="count"/> dongles (1 to 8). Their clocks differ by a few hundred ms and a few tens of ppm.
    /// </summary>
    public SimulatedDongleSet(int count)
    {
        Dongles = [.. Enumerable.Range(0, count).Select(i => new SimulatedDongle
        {
            Serial = SerialOf(i), ClockOffsetUs = 250_000L * i, ClockPpm = (i % 2 == 0 ? 1 : -1) * 20.0 * i,
        })];
    }

    /// <summary>
    /// The dongles, index = port number.
    /// </summary>
    public IReadOnlyList<SimulatedDongle> Dongles { get; }

    /// <summary>
    /// Port name of dongle <paramref name="index"/>.
    /// </summary>
    public static string PortOf(int index) => "SIM" + index;

    /// <summary>
    /// USB serial number of dongle <paramref name="index"/>.
    /// </summary>
    public static string SerialOf(int index) => "SIMSERIAL" + index;

    /// <summary>
    /// Port list of the simulation (all dongles plugged in, each with its serial number).
    /// </summary>
    public IPortEnumerator Ports => new SimulatedPorts(this);

    /// <inheritdoc />
    public ISerialTransport Open(string port)
    {
        var index = Dongles.Select((_, i) => i).FirstOrDefault(i => PortOf(i) == port, -1);
        return index < 0 ? throw new IOException($"could not open port {port}: not found") : Dongles[index].Open(port);
    }

    private sealed class SimulatedPorts(SimulatedDongleSet set) : IPortEnumerator
    {
        public IReadOnlyList<PortInfo> List() =>
            [.. set.Dongles.Select((d, i) => d.Plugged ? new PortInfo(PortOf(i), 0x2FE3, 0x0100, "XN297L Sniffer (simulated)", "", d.Serial ?? "") : null).OfType<PortInfo>()];
    }
}
