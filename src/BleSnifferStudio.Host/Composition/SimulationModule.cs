// Autofac module that replaces the real dongle by the simulated one (--simulate, tests).

using Autofac;
using BleSnifferStudio.Link;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.Host.Composition;

/// <summary>
/// Registers a <see cref="SimulatedDongle"/> as serial opener and a port list with one matching dongle. Registered
/// after the platform module so that it wins over the real hardware access.
/// </summary>
/// <param name="dongle">The simulated dongle (the caller owns it and feeds traffic into it).</param>
public sealed class SimulationModule(SimulatedDongle dongle) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterInstance(dongle).As<ISerialOpener>().ExternallyOwned();
        builder.RegisterInstance(new SimulatedPorts()).As<IPortEnumerator>().ExternallyOwned();
    }

    // Port list of the simulation: one dongle that always matches.
    private sealed class SimulatedPorts : IPortEnumerator
    {
        public IReadOnlyList<PortInfo> List() => [new PortInfo("SIM0", 0x2FE3, 0x0100, "XN297L Sniffer (simulated)")];
    }
}
