// The small types the update path passes around: a release found on the server, the verified package that gets flashed,
// and the two seams (release source, boot drive) the tests and the simulation replace.

namespace BleSnifferStudio.Firmware;

/// <summary>
/// The identity a UF2 bootloader reports in <c>INFO_UF2.TXT</c>; compared exactly (case sensitive) on both lines.
/// </summary>
/// <param name="Model">The <c>Model:</c> line.</param>
/// <param name="BoardId">The <c>Board-ID:</c> line.</param>
public sealed record BootloaderIdentity(string Model, string BoardId);

/// <summary>
/// A release as the server lists it.
/// </summary>
/// <param name="Version">Firmware version <c>X.Y.Z</c>.</param>
/// <param name="Prerelease">The release is marked as a pre-release.</param>
/// <param name="PublishedAt">When it was published, if known.</param>
/// <param name="Assets">Asset name to download URL (the source resolves them itself; the UI never touches them).</param>
public sealed record ReleaseInfo(string Version, bool Prerelease, DateTimeOffset? PublishedAt, IReadOnlyDictionary<string, string> Assets);

/// <summary>
/// An image that passed every check and is ready to flash.
/// </summary>
/// <param name="Image">The parsed image.</param>
/// <param name="Manifest">The release manifest; null for a local file, which has none.</param>
/// <param name="FileName">The file name written to the bootloader drive.</param>
/// <param name="SavedPath">Where a copy of the file is kept on disk (for the copy by hand), or null.</param>
public sealed record FirmwarePackage(Uf2Image Image, ReleaseManifest? Manifest, string FileName, string? SavedPath = null)
{
    /// <summary>
    /// The version the dongle must report after flashing, or null when it is not known (local file).
    /// </summary>
    public string? ExpectedVersion => Manifest?.Version;
}

/// <summary>
/// Where releases come from (GitHub in the application, a fake in tests and the simulation).
/// </summary>
public interface IReleaseSource
{
    /// <summary>
    /// The usable releases, newest first. Pre-releases only when <paramref name="includePrereleases"/> is set.
    /// </summary>
    Task<IReadOnlyList<ReleaseInfo>> ListAsync(bool includePrereleases, CancellationToken ct);

    /// <summary>
    /// Downloads and verifies one release (manifest, image, SHA-256, range); throws <see cref="FirmwareException"/>.
    /// </summary>
    Task<FirmwarePackage> DownloadAsync(ReleaseInfo release, CancellationToken ct);
}

/// <summary>
/// Copying to a bootloader drive failed.
/// </summary>
/// <param name="message">What went wrong.</param>
/// <param name="allBytesWritten">True when the whole image had been written (an error that only surfaces when the bootloader
/// reboots by itself afterwards).</param>
/// <param name="inner">The original exception.</param>
public sealed class BootDriveCopyException(string message, bool allBytesWritten, Exception? inner = null) : IOException(message, inner)
{
    /// <summary>
    /// The complete image was written before the error.
    /// </summary>
    public bool AllBytesWritten { get; } = allBytesWritten;
}

/// <summary>
/// A mass storage drive of a UF2 bootloader.
/// </summary>
public interface IBootDrive
{
    /// <summary>
    /// Identity of the drive (its root path); two drives with the same path are the same drive.
    /// </summary>
    string Path { get; }

    /// <summary>
    /// The <c>Model:</c> line of <c>INFO_UF2.TXT</c>.
    /// </summary>
    string Model { get; }

    /// <summary>
    /// The <c>Board-ID:</c> line of <c>INFO_UF2.TXT</c>.
    /// </summary>
    string BoardId { get; }

    /// <summary>
    /// True while the drive is still reachable.
    /// </summary>
    bool IsPresent();

    /// <summary>
    /// Writes the image as <paramref name="fileName"/> into the drive and flushes it; throws <see cref="BootDriveCopyException"/>.
    /// </summary>
    Task CopyAsync(string fileName, byte[] image, CancellationToken ct);
}

/// <summary>
/// Finds the UF2 bootloader drives that are mounted right now.
/// </summary>
public interface IBootDriveLocator
{
    /// <summary>
    /// Every drive that has an <c>INFO_UF2.TXT</c> in its root (of any board: the caller decides which one is its own).
    /// </summary>
    Task<IReadOnlyList<IBootDrive>> FindAsync(CancellationToken ct);

    /// <summary>
    /// True when a UF2 bootloader of a dongle is visible to the system although no drive is mounted (Linux without automount).
    /// Only changes the wording of a failure, never enables a write; the default says "not visible".
    /// </summary>
    Task<bool> BootloaderVisibleAsync(CancellationToken ct) => Task.FromResult(false);
}
