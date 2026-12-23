// The firmware update half of the simulated dongle: the <c>bootloader uf2</c> command, the button, the UF2 bootloader state
// (no serial port, a drive instead) and the effect of a written image (the new version and capabilities).
//
// The "firmware image" of the simulation is a normal UF2 file whose first payload bytes read "SIMFW <version>" (see
// SimulatedFirmware); writing it sets the version the dongle reports afterwards. The Fail*/Stay* switches let tests and demos
// provoke every error of the update path.

using BleSnifferStudio.Firmware;

namespace BleSnifferStudio.Simulation;

public sealed partial class SimulatedDongle
{
    private bool _bootloaderRequested;

    /// <summary>
    /// True while the dongle is in its UF2 bootloader (no serial port, the boot drive is mounted).
    /// </summary>
    public bool InBootloader { get; private set; }

    /// <summary>
    /// True when a host can open the serial port: plugged in and not in the bootloader.
    /// </summary>
    public bool Reachable => Plugged && !InBootloader;

    /// <summary>
    /// True while a host has the serial port open.
    /// </summary>
    public bool PortOpen
    {
        get
        {
            lock (_lock)
            {
                return _session?.IsOpen == true;
            }
        }
    }

    /// <summary>
    /// Identity of the boot drive of this dongle (its "root path").
    /// </summary>
    public string BootDrivePath => "SIMBOOT:" + (Serial ?? "0");

    /// <summary>
    /// The <c>Model:</c> line of the boot drive's <c>INFO_UF2.TXT</c>.
    /// </summary>
    public string BootModel { get; set; } = "nRF52840 MDK USB Dongle";

    /// <summary>
    /// The <c>Board-ID:</c> line of the boot drive's <c>INFO_UF2.TXT</c>.
    /// </summary>
    public string BootBoardId { get; set; } = "nRF52840-Dongle-v1";

    /// <summary>
    /// Number of images written so far.
    /// </summary>
    public int Flashes { get; private set; }

    /// <summary>
    /// Time the dongle needs to show up again after flashing (it is "unplugged" meanwhile); 0 = at once.
    /// </summary>
    public int ReturnDelayMs { get; set; }

    /// <summary>
    /// The next write fails; the drive stays (provokes <c>CopyFailed</c>). Resets itself.
    /// </summary>
    public volatile bool FailNextCopy;

    /// <summary>
    /// The next write makes the drive vanish half way (provokes <c>CopyInterrupted</c>). Resets itself.
    /// </summary>
    public volatile bool VanishDuringCopy;

    /// <summary>
    /// The next write succeeds but reports an error afterwards, like Windows when the bootloader reboots at once. Resets itself.
    /// </summary>
    public volatile bool ErrorAfterCompleteCopy;

    /// <summary>
    /// The command is answered with OK, but the reset into the bootloader does not happen: the dongle just restarts into its
    /// application (the port drops and comes back, no drive appears).
    /// </summary>
    public volatile bool IgnoreResetMagic;

    /// <summary>
    /// After a write the dongle stays in the bootloader (provokes <c>NoReturn</c>).
    /// </summary>
    public volatile bool StayInBootloader;

    /// <summary>
    /// After a write the dongle never comes back (provokes <c>NoReturn</c>).
    /// </summary>
    public volatile bool NeverReturns;

    /// <summary>
    /// After a write the dongle reports this version instead of the image's (provokes <c>WrongVersion</c>); null = the image's.
    /// </summary>
    public volatile string? VersionAfterFlash;

    /// <summary>
    /// The button: from normal operation the dongle resets into its bootloader (the host loses the port).
    /// </summary>
    public void PressButton()
    {
        lock (_lock)
        {
            if (Plugged && !InBootloader)
            {
                EnterBootloaderLocked();
            }
        }
    }

    // The command <c>bootloader uf2</c>: validates like the firmware; the reset follows after the OK (see StartPendingBootloader).
    private void RequestBootloader(string arg)
    {
        if (arg != "uf2")
        {
            throw new ArgumentException("bootloader needs the argument uf2");
        }

        if (Running)
        {
            throw new ArgumentException("stop the receiver first");
        }

        _bootloaderRequested = true;
    }

    // About 100 ms after the OK the dongle disconnects and resets into the bootloader.
    private void StartPendingBootloader()
    {
        if (!_bootloaderRequested)
        {
            return;
        }

        _bootloaderRequested = false;
        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            if (IgnoreResetMagic)
            {
                lock (_lock)
                {
                    _session?.Close(); // a plain restart: the host loses the port, the application is back at once
                }
            }
            else
            {
                PressButton();
            }
        });
    }

    private void EnterBootloaderLocked()
    {
        InBootloader = true;
        Running = false;
        _session?.Close(); // the serial port is gone
    }

    /// <summary>
    /// A file arrives on the boot drive: writes the image and, unless a switch says otherwise, restarts into it.
    /// </summary>
    /// <param name="image">The UF2 file.</param>
    public void ReceiveImage(byte[] image)
    {
        lock (_lock)
        {
            if (!InBootloader)
            {
                throw new BootDriveCopyException("the drive is gone", false);
            }

            if (FailNextCopy)
            {
                FailNextCopy = false;
                throw new BootDriveCopyException("simulated write error", false);
            }

            if (VanishDuringCopy)
            {
                VanishDuringCopy = false;
                InBootloader = false;
                Plugged = false;
                throw new BootDriveCopyException("the drive disappeared during the copy", false);
            }

            Flashes++;
            ApplyImage(Uf2Image.Parse(image));
            if (!StayInBootloader)
            {
                InBootloader = false;
                if (NeverReturns)
                {
                    Plugged = false;
                }
                else if (ReturnDelayMs > 0)
                {
                    Plugged = false;
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(ReturnDelayMs);
                        Plugged = true;
                    });
                }
            }

            if (ErrorAfterCompleteCopy)
            {
                ErrorAfterCompleteCopy = false;
                throw new BootDriveCopyException("simulated error at the end of the copy", true);
            }
        }
    }

    // The new firmware: its version comes from the banner of the image, its capabilities from the version.
    private void ApplyImage(Uf2Image image)
    {
        var banner = System.Text.Encoding.ASCII.GetString(image.FirstPayload).Split('\n')[0];
        if (VersionAfterFlash is { } forced)
        {
            Version = forced;
        }
        else if (banner.StartsWith(SimulatedFirmware.BannerPrefix, StringComparison.Ordinal))
        {
            Version = banner[SimulatedFirmware.BannerPrefix.Length..];
        }

        Caps = FirmwareLimits.ParseVersion(Version) is { } v && v >= new Version(2, 2, 0) ? "ble,uf2boot" : "ble";
    }
}
