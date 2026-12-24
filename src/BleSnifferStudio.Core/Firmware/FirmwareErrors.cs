// Error codes of the firmware update and the recovery hint that belongs to each of them.
//
// Every failure of the update path (download, verification, flashing) is a FirmwareException with one of these codes, so the
// UI can show the message together with a fixed hint and the tests can assert on the code instead of on text.

namespace BleSnifferStudio.Firmware;

/// <summary>
/// Why a firmware operation failed.
/// </summary>
public enum FirmwareError
{
    /// <summary>GitHub could not be reached or answered with an error.</summary>
    NetworkError,

    /// <summary>No usable release exists (or only pre-releases while they are hidden).</summary>
    NoRelease,

    /// <summary>The release manifest breaks a rule of the contract.</summary>
    ManifestInvalid,

    /// <summary>The release needs a newer studio than this one.</summary>
    UpdateNeedsNewerStudio,

    /// <summary>The image does not have the SHA-256 or size the manifest names.</summary>
    HashMismatch,

    /// <summary>The image is not a valid UF2 file for this dongle (structure, family id or address range).</summary>
    ImageInvalid,

    /// <summary>The dongle is not connected or does not report a firmware version.</summary>
    NotReady,

    /// <summary>A UF2BOOT drive was present before the operation started.</summary>
    DriveAlreadyPresent,

    /// <summary>The dongle refused the bootloader command.</summary>
    CommandRejected,

    /// <summary>The UF2BOOT drive did not appear in time.</summary>
    NoDrive,

    /// <summary>The dongle is in its bootloader, but the UF2BOOT drive is not mounted (Linux without automount).</summary>
    DriveNotMounted,

    /// <summary>A drive appeared, but it is not the bootloader of this dongle model.</summary>
    WrongBoard,

    /// <summary>More than one new drive appeared.</summary>
    AmbiguousDrive,

    /// <summary>Copying failed while the drive is still present.</summary>
    CopyFailed,

    /// <summary>The drive vanished before the image was written completely.</summary>
    CopyInterrupted,

    /// <summary>The dongle did not come back after the copy.</summary>
    NoReturn,

    /// <summary>The dongle came back with another firmware version than expected.</summary>
    WrongVersion,

    /// <summary>Another firmware operation is running.</summary>
    Busy,

    /// <summary>The operation was cancelled before anything was written.</summary>
    Cancelled,
}

/// <summary>
/// A failed firmware operation: a code, a message for the user and the recovery hint of the code.
/// </summary>
/// <param name="code">The reason.</param>
/// <param name="message">What went wrong.</param>
/// <param name="inner">The original exception.</param>
/// <param name="hint">A hint that replaces the fixed one of the code, or null.</param>
public sealed class FirmwareException(FirmwareError code, string message, Exception? inner = null, string? hint = null) : Exception(message, inner)
{
    /// <summary>
    /// The reason.
    /// </summary>
    public FirmwareError Code { get; } = code;

    /// <summary>
    /// What the user can do about it.
    /// </summary>
    public string Hint => hint ?? Hints.Of(Code);
}

/// <summary>
/// The recovery hints of the error codes (shown below the message).
/// </summary>
public static class Hints
{
    /// <summary>
    /// The last sentence of the generic "did not come back" hint.
    /// </summary>
    public const string VirtualMachineNote = "In a virtual machine a likely cause is a USB pass-through by vendor/product id: the bootloader uses another id than the firmware, so pass the dongle through by USB port.";

    /// <summary>
    /// The hint of "did not come back" after the bootloader was entered by command (no virtual machine wording).
    /// </summary>
    public const string ReplugAfterCommand = "The dongle left the bus after the flash. Unplug it and plug it in again; the program connects by itself. If a UF2BOOT drive shows up instead, copy the file again.";

    /// <summary>
    /// The hint of <paramref name="code"/>.
    /// </summary>
    public static string Of(FirmwareError code) => code switch
    {
        FirmwareError.NetworkError => "Check the connection or use a local .uf2 file.",
        FirmwareError.NoRelease => "Pre-releases are hidden; enable them in the Firmware options if you want to try one.",
        FirmwareError.ManifestInvalid => "Nothing was written. Try again later; if it persists, report it.",
        FirmwareError.UpdateNeedsNewerStudio => "Update the studio.",
        FirmwareError.HashMismatch or FirmwareError.ImageInvalid => "Nothing was written. Try again; if it persists, report it.",
        FirmwareError.NotReady => "Connect it first (Dongles page).",
        FirmwareError.DriveAlreadyPresent => "Another dongle is in the bootloader. Finish or unplug it first.",
        FirmwareError.CommandRejected => "Guided mode follows: press the button once.",
        FirmwareError.NoDrive => "Press the button on the dongle once (LED green), check the USB cable, then press Retry.",
        FirmwareError.DriveNotMounted => "Mount it (Linux: install the automount rule with install-linux.sh, or mount the UF2BOOT volume for the service user by hand), then press Retry.",
        FirmwareError.WrongBoard or FirmwareError.AmbiguousDrive => "Unplug the other devices and retry.",
        FirmwareError.CopyFailed => "The dongle is still in the bootloader and cannot be damaged. Retry the copy, or copy the saved file by hand.",
        FirmwareError.CopyInterrupted => "Replug the dongle, press the button and retry. The bootloader itself is never overwritten.",
        FirmwareError.NoReturn => "Unplug and replug it. If a UF2BOOT drive shows up, copy the file again. " + VirtualMachineNote,
        FirmwareError.WrongVersion => "Flash again; if it persists, copy the file by hand and report it.",
        FirmwareError.Busy => "Wait until it has finished.",
        FirmwareError.Cancelled => "Nothing was changed on the dongle.",
        _ => "",
    };
}
