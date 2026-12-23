// The downloaded firmware files on disk: <data dir>/firmware/<version>/ with the UF2 file and its manifest.
//
// A stored release can be flashed later without the network, and the path is what the user is told when a Linux box has no
// mounted boot drive ("copy this file by hand"). Files are written under a temporary name and renamed, so a half written file
// is never taken for a good one; loading verifies everything again.

namespace BleSnifferStudio.Firmware;

/// <summary>
/// The folder of stored firmware releases.
/// </summary>
/// <param name="root">The folder (created on first save).</param>
public sealed class FirmwareStore(string root)
{
    /// <summary>
    /// The folder.
    /// </summary>
    public string Root => root;

    /// <summary>
    /// Stores the image (and the manifest) of a release; returns the path of the UF2 file.
    /// </summary>
    /// <param name="package">A verified package with a manifest.</param>
    public string Save(FirmwarePackage package)
    {
        var manifest = package.Manifest ?? throw new ArgumentException("only a release with a manifest is stored", nameof(package));
        var dir = Path.Combine(root, manifest.Version);
        Directory.CreateDirectory(dir);
        WriteAtomic(Path.Combine(dir, "manifest.json"), System.Text.Encoding.UTF8.GetBytes(manifest.Json));
        var path = Path.Combine(dir, manifest.Uf2File);
        WriteAtomic(path, package.Image.Bytes);
        return path;
    }

    /// <summary>
    /// The versions stored (newest first) that load and verify.
    /// </summary>
    public IReadOnlyList<string> Versions() =>
        !Directory.Exists(root)
            ? []
            : [.. Directory.EnumerateDirectories(root).Select(Path.GetFileName).OfType<string>()
                .Where(v => FirmwareLimits.ParseVersion(v) is not null && Load(v) is not null)
                .OrderByDescending(v => FirmwareLimits.ParseVersion(v))];

    /// <summary>
    /// Loads and verifies a stored release; null when it is missing or damaged.
    /// </summary>
    /// <param name="version">The version, <c>X.Y.Z</c>.</param>
    public FirmwarePackage? Load(string version)
    {
        if (FirmwareLimits.ParseVersion(version) is null)
        {
            return null; // never build a path from anything but a version
        }

        try
        {
            var dir = Path.Combine(root, version);
            var manifest = ReleaseManifest.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")));
            var path = Path.Combine(dir, manifest.Uf2File);
            var image = Uf2Image.Parse(File.ReadAllBytes(path));
            image.Verify(manifest);
            return manifest.Version == version ? new FirmwarePackage(image, manifest, manifest.Uf2File, path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FirmwareException)
        {
            return null;
        }
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var part = path + ".part";
        File.WriteAllBytes(part, bytes);
        File.Move(part, path, true);
    }
}
