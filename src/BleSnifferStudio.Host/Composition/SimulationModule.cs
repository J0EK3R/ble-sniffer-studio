// Autofac module that replaces the real dongle by the simulated one (--simulate, tests).

using Autofac;
using BleSnifferStudio.Link;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Registers simulated dongles as serial opener and a port list with matching dongles. Registered
/// after the platform module so that it wins over the real hardware access.
/// </summary>
public sealed class SimulationModule : Module
{
    private readonly ISerialOpener _opener;
    private readonly IPortEnumerator _ports;

    /// <summary>
    /// The classic simulation: one dongle on the port SIM0.
    /// </summary>
    /// <param name="dongle">The simulated dongle.</param>
    public SimulationModule(SimulatedDongle dongle)
    {
        _opener = dongle;
        _ports = new SimulatedPorts();
    }

    /// <summary>
    /// Several simulated dongles (ports SIM0, SIM1, ... each with its own serial number).
    /// </summary>
    /// <param name="set">The simulated dongles.</param>
    public SimulationModule(SimulatedDongleSet set)
    {
        _opener = set;
        _ports = set.Ports;
    }

    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterInstance(_opener).As<ISerialOpener>().ExternallyOwned();
        builder.RegisterInstance(_ports).As<IPortEnumerator>().ExternallyOwned();
    }

    // Port list of the simulation: one dongle that always matches.
    private sealed class SimulatedPorts : IPortEnumerator
    {
        public IReadOnlyList<PortInfo> List() => [new PortInfo("SIM0", 0x2FE3, 0x0100, "XN297L Sniffer (simulated)")];
    }
}
