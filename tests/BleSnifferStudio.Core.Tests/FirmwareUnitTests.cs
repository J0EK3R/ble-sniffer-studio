// Tests of the dongle side of the firmware update: capability detection, the bootloader command of the simulated firmware
// and the unit operations that enter the bootloader without forgetting the wish to capture.

using BleSnifferStudio.Engine;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.Link;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class FirmwareUnitTests : IAsyncDisposable
{
    private EngineRig? _rig;

    public async ValueTask DisposeAsync()
    {
        if (_rig is not null)
        {
            await _rig.DisposeAsync();
        }
    }

    // A rig whose dongle reports the given capabilities (the link re-reads them on reconnect).
    private async Task<EngineRig> RigAsync(string caps, string version = "2.2.0")
    {
        _rig = await EngineRig.CreateAsync(version: version);
        _rig.Dongle.Caps = caps;
        await _rig.Engine.Primary.DisconnectAsync();
        _rig.Engine.Primary.Connect();
        Assert.True(await Polling.UntilAsync(() => _rig.Engine.Primary.Link.State == LinkStates.Connected && _rig.Engine.Primary.Settled));
        return _rig;
    }

    [Theory]
    [InlineData("ble", false, new[] { "ble" })]
    [InlineData("ble,uf2boot", true, new[] { "ble", "uf2boot" })]
    [InlineData("uf2boot", true, new[] { "uf2boot" })]
    [InlineData("ble,uf2bootx", false, new[] { "ble", "uf2bootx" })] // tokens, never substrings
    public async Task CapabilitiesAreComparedAsTokens(string caps, bool command, string[] tokens)
    {
        var rig = await RigAsync(caps);
        var link = rig.Engine.Primary.Link;
        Assert.Equal(tokens, link.Caps);
        Assert.Equal(command, link.SupportsBootloaderCommand);
    }

    [Fact]
    public async Task AnOldFirmwareWithoutCapsHasNone()
    {
        var rig = await RigAsync("");
        Assert.Empty(rig.Engine.Primary.Link.Caps);
        Assert.False(rig.Engine.Primary.Link.SupportsBootloaderCommand);
    }

    [Fact]
    public async Task TheSimulatedCommandRejectsLikeTheFirmware()
    {
        var rig = await RigAsync("ble,uf2boot");
        var link = rig.Engine.Primary.Link;
        var noArg = await Assert.ThrowsAsync<DongleException>(() => link.CommandAsync("bootloader"));
        Assert.Contains("needs the argument uf2", noArg.Message);
        await link.CommandAsync("start");
        var running = await Assert.ThrowsAsync<DongleException>(() => link.CommandAsync("bootloader uf2"));
        Assert.Contains("stop the receiver first", running.Message);
        Assert.False(rig.Dongle.InBootloader);
    }

    [Fact]
    public async Task AFirmwareWithoutTheCommandAnswersUnknownCommand()
    {
        var rig = await RigAsync("ble");
        var error = await Assert.ThrowsAsync<DongleException>(() => rig.Engine.Primary.Link.CommandAsync("bootloader uf2"));
        Assert.Contains("unknown command", error.Message);
    }

    [Fact]
    public async Task EnteringTheBootloaderKeepsTheWishToCaptureAndTheDongleComesBackCapturing()
    {
        var rig = await RigAsync("ble,uf2boot", "2.2.0");
        var unit = rig.Engine.Primary;
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        Assert.True(unit.Running);

        await unit.EnterBootloaderAsync();

        Assert.Contains("bootloader uf2", rig.Dongle.Sent);
        Assert.Equal(LinkStates.Released, unit.Link.State); // the supervisor must not reopen the vanished port
        Assert.True(unit.WantRunning);
        Assert.True(await Polling.UntilAsync(() => rig.Dongle.InBootloader));

        // the drive appears, the new firmware is written, the port comes back and the old state is restored
        var drive = Assert.Single(await new SimulatedBootDrives([rig.Dongle]).FindAsync(default));
        await drive.CopyAsync("x.uf2", SimulatedFirmware.Image("2.3.0"), default);
        Assert.Equal("2.3.0", rig.Dongle.Version);
        unit.Connect();
        Assert.True(await Polling.UntilAsync(() => unit.Link.State == LinkStates.Connected && unit.Settled && unit.Running));
        Assert.Equal("2.3.0", unit.Link.FwVersion);
        Assert.Equal("ble", rig.Dongle.Mode);
        Assert.True(rig.Dongle.Running);
    }

    [Fact]
    public async Task TheCommandIsRefusedWithoutTheCapability()
    {
        var rig = await RigAsync("ble", "2.1.0");
        var error = await Assert.ThrowsAsync<FirmwareException>(() => rig.Engine.Primary.EnterBootloaderAsync());
        Assert.Equal(FirmwareError.CommandRejected, error.Code);
        Assert.DoesNotContain("bootloader uf2", rig.Dongle.Sent);
        Assert.Equal(LinkStates.Connected, rig.Engine.Primary.Link.State); // untouched
    }

    [Fact]
    public async Task TheGuidedPathReleasesThePortAndTheButtonStartsTheBootloader()
    {
        var rig = await RigAsync("ble", "2.1.0");
        var unit = rig.Engine.Primary;
        await rig.Engine.StartAsync();

        await unit.PrepareManualBootloaderAsync();
        Assert.Equal(LinkStates.Released, unit.Link.State);
        Assert.True(unit.WantRunning);
        Assert.False(rig.Dongle.InBootloader);

        rig.Dongle.PressButton();
        Assert.True(rig.Dongle.InBootloader);
        Assert.Throws<IOException>(() => rig.Dongle.Open("SIM0")); // no serial port in the bootloader
    }

    [Fact]
    public async Task AWrittenImageSetsVersionAndCapabilities()
    {
        var rig = await RigAsync("ble", "2.1.0");
        rig.Dongle.PressButton();
        var drive = Assert.Single(await new SimulatedBootDrives([rig.Dongle]).FindAsync(default));
        Assert.Equal("nRF52840 MDK USB Dongle", drive.Model);
        await drive.CopyAsync("x.uf2", SimulatedFirmware.Image("2.2.0"), default);
        Assert.Equal("2.2.0", rig.Dongle.Version);
        Assert.Equal("ble,uf2boot", rig.Dongle.Caps);
        Assert.False(rig.Dongle.InBootloader);
        Assert.Empty(await new SimulatedBootDrives([rig.Dongle]).FindAsync(default));
    }
}
