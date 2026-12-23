// Tests that a failing port enumerator never keeps a dongle with a configured port from connecting.

using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class PortLookupFailureTests
{
    // An enumerator that fails the way a broken WMI lookup does.
    private sealed class ThrowingPorts : IPortEnumerator
    {
        public int Calls { get; private set; }

        public IReadOnlyList<PortInfo> List()
        {
            Calls++;
            throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
        }
    }

    private static string Select(DongleSpec spec) => spec.PortSelector();

    /// <summary>
    /// A single dongle with a configured port selects it without even asking the enumerator.
    /// </summary>
    [Fact]
    public void SingleDongleWithFixedPortNeverEnumerates()
    {
        var ports = new ThrowingPorts();
        var settings = new Settings { Sniffer = { Port = "COM8" } };
        var spec = Assert.Single(DongleSpecBuilder.Build(settings, new Simulation.SimulatedDongle(), ports, new PortClaims()));
        Assert.Equal("COM8", Select(spec));
        Assert.Equal(0, ports.Calls);
    }

    /// <summary>
    /// A single dongle without a port reports the enumerator failure as a PortException with the reason.
    /// </summary>
    [Fact]
    public void SingleDongleAutoReportsFailureAsPortException()
    {
        var spec = Assert.Single(DongleSpecBuilder.Build(new Settings(), new Simulation.SimulatedDongle(), new ThrowingPorts(), new PortClaims()));
        Assert.Contains("cannot list the serial ports: Operation is not valid", Assert.Throws<PortException>(() => Select(spec)).Message);
    }

    /// <summary>
    /// Every entry of a multi dongle setup with a port connects although the enumerator fails; entries by serial or automatic report the failure.
    /// </summary>
    [Fact]
    public void MultiDongleFixedPortsSurviveFailingEnumerator()
    {
        var settings = new Settings
        {
            Sniffer =
            {
                Dongles =
                [
                    new DongleSettings { Id = "a", Port = "COM8" },
                    new DongleSettings { Id = "b", Port = "COM9" },
                    new DongleSettings { Id = "c", Serial = "SER-C" },
                ],
            },
        };
        var specs = DongleSpecBuilder.Build(settings, new Simulation.SimulatedDongle(), new ThrowingPorts(), new PortClaims());
        Assert.Equal("COM8", Select(specs[0]));
        Assert.Equal("COM9", Select(specs[1]));
        Assert.Null(specs[0].SerialProvider!()); // no serial known, still fine
        Assert.Contains("cannot list the serial ports", Assert.Throws<PortException>(() => Select(specs[2])).Message);
    }

    /// <summary>
    /// A working enumerator still gives the serial number of a configured port.
    /// </summary>
    [Fact]
    public void FixedPortStillReportsSerialWhenEnumeratorWorks()
    {
        var settings = new Settings { Sniffer = { Dongles = [new DongleSettings { Id = "a", Port = "COM8" }] } };
        var spec = Assert.Single(DongleSpecBuilder.Build(settings, new Simulation.SimulatedDongle(), new FixedPorts(new PortInfo("COM8", Serial: "SER-A")), new PortClaims()));
        Assert.Equal("COM8", Select(spec));
        Assert.Equal("SER-A", spec.SerialProvider!());
    }

    private sealed class FixedPorts(params PortInfo[] infos) : IPortEnumerator
    {
        public IReadOnlyList<PortInfo> List() => infos;
    }
}
