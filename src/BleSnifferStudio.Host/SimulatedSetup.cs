// The simulated hardware of --simulate / --simulate-dongles: the dongles, their traffic and the module that plugs them in.

using BleSnifferStudio.Config;
using BleSnifferStudio.Host.Composition;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.Host;

/// <summary>
/// One simulated dongle, or several, with a traffic generator each.
/// </summary>
public sealed class SimulatedSetup : IAsyncDisposable
{
    private readonly List<SimulatedTraffic> _traffic;

    private SimulatedSetup(SimulationModule module, List<SimulatedTraffic> traffic)
    {
        Module = module;
        _traffic = traffic;
    }

    /// <summary>
    /// The module that replaces the real serial access (register it after the platform module).
    /// </summary>
    public SimulationModule Module { get; }

    /// <summary>
    /// Creates the simulation. One dongle is the classic simulation; with several, each dongle only hears the channels it is
    /// set to and plays the simulated connection while it follows a device.
    /// </summary>
    /// <param name="settings">Settings: configured dongle entries decide the number of dongles when there are several.</param>
    /// <param name="requested">Number of dongles requested on the command line.</param>
    public static SimulatedSetup Create(Settings settings, int requested)
    {
        var count = Math.Max(requested, settings.Sniffer.Dongles.Count);
        if (count < 2)
        {
            var single = new SimulatedDongle();
            return new SimulatedSetup(DemoUpdate(new SimulationModule(single), [single]), [new SimulatedTraffic(single)]);
        }

        var set = new SimulatedDongleSet(count);
        return new SimulatedSetup(DemoUpdate(new SimulationModule(set), set.Dongles), [.. set.Dongles.Select(d => new SimulatedTraffic(d, requireFollow: true))]);
    }

    // Makes the firmware update watchable in --simulate: the "user" presses the button 1.5 s after being asked, and a flashed
    // dongle needs 1.5 s to come back. The dongles themselves keep the defaults (version 2.1.0, no bootloader command).
    private static SimulationModule DemoUpdate(SimulationModule module, IReadOnlyList<SimulatedDongle> dongles)
    {
        module.Drives.AutoButton = TimeSpan.FromMilliseconds(1500);
        foreach (var dongle in dongles)
        {
            dongle.ReturnDelayMs = 1500;
        }

        return module;
    }

    /// <summary>
    /// Starts the traffic.
    /// </summary>
    public void Start()
    {
        foreach (var traffic in _traffic)
        {
            traffic.Start();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var traffic in _traffic)
        {
            await traffic.DisposeAsync();
        }
    }
}
