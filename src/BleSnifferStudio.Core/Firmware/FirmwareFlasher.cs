// The flash sequence for one dongle: verify, stop, enter the bootloader (by command or by button), find the drive, copy,
// wait for the dongle, check the version.
//
// Safety rules enforced here, in this order, before anything is written:
//  * the image is parsed and verified again (never trust the caller);
//  * no bootloader drive of this dongle model was mounted before we started (one dongle at a time);
//  * the target is the ONE drive that appeared after we asked the dongle to enter its bootloader, and its INFO_UF2.TXT names
//    one of the accepted bootloader identities (the manifest's primary pair and its "accepted" list, plus the identities this
//    studio knows: bootloader 0.2.13 and 0.7.1);
//  * only a plain file is written into the root of that drive (the bootloader itself and the MBR cannot be reached: the image
//    range was checked against 0x1000..0xAD000, and the bootloader ignores everything else).
// Whatever happens, the serial port of the unit is taken again at the end, so a failed update never leaves the dongle released.

using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BleSnifferStudio.Firmware;

/// <summary>
/// The steps of a flash, in order.
/// </summary>
public enum FlashStep
{
    /// <summary>Checking the image and the dongle.</summary>
    Checking,

    /// <summary>A running recording is being stopped.</summary>
    StoppingRecording,

    /// <summary>The capture of this dongle is being stopped.</summary>
    StoppingCapture,

    /// <summary>The dongle is asked to enter its bootloader.</summary>
    EnteringBootloader,

    /// <summary>Waiting for the user to press the button.</summary>
    WaitingForButton,

    /// <summary>Waiting for the bootloader drive.</summary>
    FindingDrive,

    /// <summary>Copying the image.</summary>
    Copying,

    /// <summary>Waiting for the dongle to come back.</summary>
    WaitingForDongle,

    /// <summary>Checking the reported version.</summary>
    CheckingVersion,

    /// <summary>Finished successfully.</summary>
    Done,
}

/// <summary>
/// One progress report.
/// </summary>
/// <param name="Step">The step that starts now.</param>
/// <param name="Text">What happens or what the user has to do.</param>
public sealed record FlashProgress(FlashStep Step, string Text);

/// <summary>
/// The outcome of a successful flash.
/// </summary>
/// <param name="OldVersion">Version before.</param>
/// <param name="NewVersion">Version the dongle reports now.</param>
/// <param name="VersionVerified">True when the new version was compared with the expected one (not possible for a local file).</param>
/// <param name="RecordingStopped">A running recording was stopped and saved first.</param>
public sealed record FlashResult(string? OldVersion, string? NewVersion, bool VersionVerified, bool RecordingStopped);

/// <summary>
/// The waiting times of the sequence (tests use milliseconds).
/// </summary>
public sealed class FlashTimings
{
    /// <summary>How long the drive may take after the command.</summary>
    public TimeSpan CommandDrive { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How long the user has to press the button.</summary>
    public TimeSpan GuidedDrive { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>How long the drive may stay after the copy before we look for the dongle anyway.</summary>
    public TimeSpan Vanish { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long the dongle may take to come back.</summary>
    public TimeSpan Return { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long without a serial port (after the drive has vanished) before the user is told that replugging is safe.</summary>
    public TimeSpan ReplugHint { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Time between two looks at the drives.</summary>
    public TimeSpan Poll { get; init; } = TimeSpan.FromMilliseconds(500);
}

/// <summary>
/// Runs the flash sequence; see the file header.
/// </summary>
/// <param name="locator">Finds the bootloader drives.</param>
/// <param name="engine">The engine (to stop a recording).</param>
/// <param name="timings">Waiting times; null = the real ones.</param>
/// <param name="log">Logger (optional).</param>
public sealed class FirmwareFlasher(IBootDriveLocator locator, ISnifferEngine engine, FlashTimings? timings = null, ILogger? log = null)
{
    private readonly FlashTimings _timings = timings ?? new FlashTimings();
    private readonly ILogger _log = log ?? NullLogger.Instance;

    /// <summary>
    /// Flashes <paramref name="package"/> onto the dongle of <paramref name="unit"/>; throws <see cref="FirmwareException"/>.
    /// </summary>
    /// <param name="unit">The dongle.</param>
    /// <param name="package">The image; it is verified again here.</param>
    /// <param name="progress">Receives every step.</param>
    /// <param name="ct">Cancels until the copy starts; from then on the sequence runs to its end.</param>
    public async Task<FlashResult> RunAsync(DongleUnit unit, FirmwarePackage package, Action<FlashProgress> progress, CancellationToken ct)
    {
        try
        {
            return await SequenceAsync(unit, package, progress, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new FirmwareException(FirmwareError.Cancelled, "The update was cancelled.");
        }
        finally
        {
            // never leave the dongle released: after a failure the supervisor keeps retrying until it is back
            if (unit.Link.State == LinkStates.Released)
            {
                unit.Connect();
            }
        }
    }

    private async Task<FlashResult> SequenceAsync(DongleUnit unit, FirmwarePackage package, Action<FlashProgress> progress, CancellationToken ct)
    {
        // 1. check everything before anything is touched
        progress(new(FlashStep.Checking, "Checking the firmware file and the dongle."));
        var image = Uf2Image.Parse(package.Image.Bytes);
        if (package.Manifest is { } manifest)
        {
            image.Verify(manifest);
        }

        var accepted = AcceptedIdentities(package.Manifest);
        if (unit.Link.State != LinkStates.Connected || unit.Link.FwVersion is null)
        {
            throw new FirmwareException(FirmwareError.NotReady, "The dongle is not connected.");
        }

        var oldVersion = unit.Link.FwVersion;
        var before = await locator.FindAsync(ct);
        if (before.Any(d => accepted.Contains(new BootloaderIdentity(d.Model, d.BoardId))))
        {
            throw new FirmwareException(FirmwareError.DriveAlreadyPresent, "A UF2BOOT drive is already present.");
        }

        var known = before.Select(d => d.Path).ToHashSet(StringComparer.Ordinal);

        // 2. a recording would lose frames of this dongle: end it properly first
        var recordingStopped = StopRecording(progress);

        // 3-5. bootloader and drive
        var (drive, enteredByCommand) = await EnterBootloaderAsync(unit, accepted, known, progress, ct);

        // 6. copy: from here on a cancel is ignored, a half written image must not be left unattended
        ct.ThrowIfCancellationRequested();
        progress(new(FlashStep.Copying, $"Copying {package.FileName} to {drive.Path}."));
        await CopyAsync(drive, package);

        // 7. the bootloader restarts into the new firmware by itself
        progress(new(FlashStep.WaitingForDongle, "Copy finished. Waiting for the dongle to restart."));
        var driveGone = await WaitUntilAsync(() => !drive.IsPresent(), _timings.Vanish);
        unit.Connect();
        if (!await WaitForReturnAsync(unit, driveGone, progress))
        {
            // after a command-entered flash the likely cause is the dongle itself, not a virtual machine: say what to do about it
            throw new FirmwareException(FirmwareError.NoReturn, $"The dongle did not come back within {_timings.Return.TotalSeconds:0} s.",
                hint: enteredByCommand ? Hints.ReplugAfterCommand : null);
        }

        // 8. the dongle must report the version we wrote
        progress(new(FlashStep.CheckingVersion, "Checking the firmware version."));
        var now = unit.Link.FwVersion;
        if (package.ExpectedVersion is { } expected && now != expected)
        {
            throw new FirmwareException(FirmwareError.WrongVersion, $"The dongle reports {now ?? "no version"} instead of {expected} after flashing.");
        }

        progress(new(FlashStep.Done, $"Done: {oldVersion} to {now}."));
        return new FlashResult(oldVersion, now, package.ExpectedVersion is not null, recordingStopped);
    }

    // The identities a drive may show: the ones of the manifest (primary first) and the ones this studio knows, without duplicates.
    private static HashSet<BootloaderIdentity> AcceptedIdentities(ReleaseManifest? manifest) =>
        [.. (manifest?.AcceptedBootloaders ?? []).Concat(FirmwareLimits.KnownBootloaders)];

    // Waits for the dongle to be connected again. When the drive has vanished (the image is in and the bootloader has left the
    // drive) and still no port shows up after ReplugHint, the user is told that unplugging and replugging is safe now; this is never
    // said while the drive is still there, because unplugging then could interrupt the copy.
    private async Task<bool> WaitForReturnAsync(DongleUnit unit, bool driveGone, Action<FlashProgress> progress)
    {
        Func<bool> connected = () => unit.Link.State == LinkStates.Connected;
        if (!driveGone || _timings.ReplugHint >= _timings.Return)
        {
            return await WaitUntilAsync(connected, _timings.Return);
        }

        if (await WaitUntilAsync(connected, _timings.ReplugHint))
        {
            return true;
        }

        progress(new(FlashStep.WaitingForDongle, $"The dongle has not shown up for {_timings.ReplugHint.TotalSeconds:0} s. The image is written and the drive is gone, "
            + "so it is safe now to unplug the dongle and plug it in again; the program connects by itself."));
        return await WaitUntilAsync(connected, _timings.Return - _timings.ReplugHint);
    }

    // Ends a running recording (it is saved, not restarted).
    private bool StopRecording(Action<FlashProgress> progress)
    {
        if (engine.Status()["recording"] is null)
        {
            return false;
        }

        progress(new(FlashStep.StoppingRecording, "Stopping and saving the running recording."));
        try
        {
            engine.RecordStop();
            return true;
        }
        catch (Recording.RecordingException ex)
        {
            _log.LogWarning("recording could not be stopped before flashing: {Message}", ex.Message); // it ended by itself meanwhile
            return false;
        }
    }

    // Puts the dongle into its bootloader (command, else button) and returns the one new drive of this dongle model and whether
    // the bootloader was entered by command.
    private async Task<(IBootDrive Drive, bool ByCommand)> EnterBootloaderAsync(DongleUnit unit, HashSet<BootloaderIdentity> accepted,
        HashSet<string> known, Action<FlashProgress> progress, CancellationToken ct)
    {
        progress(new(FlashStep.StoppingCapture, "Stopping the capture of this dongle."));
        var guidedNote = "";
        if (unit.Link.SupportsBootloaderCommand)
        {
            progress(new(FlashStep.EnteringBootloader, "Asking the dongle to enter its bootloader."));
            try
            {
                await unit.EnterBootloaderAsync(ct);
                if (await WaitForDriveAsync(accepted, known, _timings.CommandDrive, ct) is { } found)
                {
                    return (found, true);
                }

                // the bootloader is running but nothing is mounted (headless Linux): pressing the button would not help
                if (await locator.BootloaderVisibleAsync(ct))
                {
                    throw NotMounted();
                }

                // the port may come back without a drive: the dongle ignored the reset and restarted into the application
                guidedNote = "The dongle did not enter the bootloader by itself. ";
            }
            catch (FirmwareException ex) when (ex.Code == FirmwareError.CommandRejected)
            {
                guidedNote = "The dongle refused the bootloader command. ";
            }
        }

        // guided path (also the fallback of the command path; letting go of a released port again does no harm)
        await unit.PrepareManualBootloaderAsync(ct);
        progress(new(FlashStep.WaitingForButton, guidedNote + "Press the button on the dongle once; the LED turns green and a drive appears."));
        var guided = await WaitForDriveAsync(accepted, known, _timings.GuidedDrive, ct);
        if (guided is not null)
        {
            return (guided, false);
        }

        throw await locator.BootloaderVisibleAsync(ct) ? NotMounted() : new FirmwareException(FirmwareError.NoDrive, "The UF2BOOT drive did not appear.");
    }

    // The failure for a bootloader that is running but not mounted.
    private static FirmwareException NotMounted() =>
        new(FirmwareError.DriveNotMounted, "The dongle is in its bootloader, but the UF2BOOT drive is not mounted.");

    // Polls for exactly one new drive; null when none appeared in time. More than one, or a drive of another board, is an error.
    private async Task<IBootDrive?> WaitForDriveAsync(HashSet<BootloaderIdentity> accepted, HashSet<string> known, TimeSpan limit, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + limit;
        while (true)
        {
            var fresh = (await locator.FindAsync(ct)).Where(d => !known.Contains(d.Path)).ToList();
            if (fresh.Count > 1)
            {
                throw new FirmwareException(FirmwareError.AmbiguousDrive, "More than one UF2BOOT drive appeared.");
            }

            if (fresh.Count == 1)
            {
                return accepted.Contains(new BootloaderIdentity(fresh[0].Model, fresh[0].BoardId))
                    ? fresh[0]
                    : throw new FirmwareException(FirmwareError.WrongBoard, $"The drive '{fresh[0].Model} / {fresh[0].BoardId}' is not the nRF52840 MDK USB Dongle.");
            }

            if (DateTime.UtcNow >= deadline)
            {
                return null;
            }

            await Task.Delay(_timings.Poll, ct);
        }
    }

    // Writes the file and classifies a failure by what is still known about the drive.
    private static async Task CopyAsync(IBootDrive drive, FirmwarePackage package)
    {
        try
        {
            await drive.CopyAsync(package.FileName, package.Image.Bytes, CancellationToken.None);
        }
        catch (BootDriveCopyException ex) when (ex.AllBytesWritten)
        {
            // the bootloader rebooted as soon as the last block was in (drive gone or about to go); waiting and the version check decide
        }
        catch (IOException ex) when (drive.IsPresent())
        {
            throw new FirmwareException(FirmwareError.CopyFailed, $"Copying to the drive failed ({ex.Message}).", ex);
        }
        catch (IOException ex)
        {
            throw new FirmwareException(FirmwareError.CopyInterrupted, "The drive disappeared during the copy.", ex);
        }
    }

    // Polls a condition every 100 ms; false when the time ran out.
    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan limit)
    {
        var deadline = DateTime.UtcNow + limit;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(100, Math.Max(5, limit.TotalMilliseconds / 20))));
        }

        return true;
    }
}
