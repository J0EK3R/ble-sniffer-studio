// Finds mounted UF2 bootloader drives and writes the image to one of them.
//
// A drive counts as a UF2 drive only if its root holds INFO_UF2.TXT; the volume label (UF2BOOT) is not trusted, because
// operating systems report labels unreliably. Whether it is the drive of OUR dongle is decided by the caller from the Model and
// Board-ID lines. Looking at a drive can block for seconds (a sleeping card reader), so every probe runs on the thread pool
// with a time limit.
//
// The studio never mounts anything: on Linux and macOS only drives that are already mounted are seen (the desktop does it, or on a
// headless Linux the automount rule of install-linux.sh). BootloaderVisibleAsync tells a bootloader that is there but not mounted.

namespace BleSnifferStudio.Firmware;

/// <summary>
/// The real locator: scans the drives of this computer.
/// </summary>
public sealed class Uf2BootDrives : IBootDriveLocator
{
    /// <summary>
    /// Name of the identification file in the root of every UF2 bootloader drive.
    /// </summary>
    public const string InfoFile = "INFO_UF2.TXT";

    /// <summary>
    /// USB vendor id (hex text, as sysfs shows it) of the UF2 bootloader of the dongle.
    /// </summary>
    public const string BootloaderVendorId = "2886";

    /// <summary>
    /// USB product id (hex text, as sysfs shows it) of the UF2 bootloader of the dongle.
    /// </summary>
    public const string BootloaderProductId = "f00f";

    private readonly Func<IEnumerable<string>> _roots;
    private readonly TimeSpan _probeLimit;
    private readonly string _byLabelPath;
    private readonly string _usbDevicesDir;

    /// <summary>
    /// Creates the locator.
    /// </summary>
    /// <param name="roots">The directories to look at (a test passes temporary directories); null = the drives of this computer.</param>
    /// <param name="probeLimit">Longest time one directory may take; null = 3 seconds.</param>
    /// <param name="byLabelPath">The block device link of the label UF2BOOT (Linux); null = <c>/dev/disk/by-label/UF2BOOT</c>.</param>
    /// <param name="usbDevicesDir">The sysfs directory of the USB devices (Linux); null = <c>/sys/bus/usb/devices</c>.</param>
    public Uf2BootDrives(Func<IEnumerable<string>>? roots = null, TimeSpan? probeLimit = null, string? byLabelPath = null, string? usbDevicesDir = null)
    {
        _byLabelPath = byLabelPath ?? "/dev/disk/by-label/UF2BOOT";
        _usbDevicesDir = usbDevicesDir ?? "/sys/bus/usb/devices";
        _roots = roots ?? DefaultRoots;
        _probeLimit = probeLimit ?? TimeSpan.FromSeconds(3);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<IBootDrive>> FindAsync(CancellationToken ct)
    {
        var probes = _roots().Distinct(StringComparer.Ordinal).Select(root => ProbeAsync(root, ct)).ToList();
        var drives = await Task.WhenAll(probes);
        return [.. drives.OfType<IBootDrive>()];
    }

    /// <inheritdoc />
    public async Task<bool> BootloaderVisibleAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false; // the other systems mount by themselves: nothing to tell
        }

        var probe = Task.Run(BootloaderVisible, CancellationToken.None);
        var finished = await Task.WhenAny(probe, Task.Delay(_probeLimit, ct));
        ct.ThrowIfCancellationRequested();
        return finished == probe && await probe;
    }

    /// <summary>
    /// Reads the <c>Model:</c> and <c>Board-ID:</c> lines of an <c>INFO_UF2.TXT</c>; null when either is missing.
    /// </summary>
    /// <param name="text">The content of the file.</param>
    public static (string Model, string BoardId)? ParseInfo(string text)
    {
        string? model = null, board = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Model:", StringComparison.Ordinal))
            {
                model = line["Model:".Length..].Trim();
            }
            else if (line.StartsWith("Board-ID:", StringComparison.Ordinal))
            {
                board = line["Board-ID:".Length..].Trim();
            }
        }

        return model is { Length: > 0 } && board is { Length: > 0 } ? (model, board) : null;
    }

    // True when the system has a block device labelled UF2BOOT or a USB device with the bootloader's ids; any error means "no".
    private bool BootloaderVisible()
    {
        try
        {
            if (File.Exists(_byLabelPath) || Directory.Exists(_byLabelPath))
            {
                return true;
            }

            return Directory.EnumerateDirectories(_usbDevicesDir).Any(dir =>
                ReadId(dir, "idVendor") == BootloaderVendorId && ReadId(dir, "idProduct") == BootloaderProductId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The trimmed content of one sysfs attribute file; null when it is not there.
    private static string? ReadId(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    // The places a bootloader drive can be: every drive letter, and the usual mount directories of Linux and macOS.
    private static IEnumerable<string> DefaultRoots()
    {
        var roots = new List<string>();
        try
        {
            roots.AddRange(DriveInfo.GetDrives().Select(d => d.Name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the list is not available: the mount directories below may still work
        }

        if (!OperatingSystem.IsWindows())
        {
            roots.AddRange(MountDirectories("/media", 2)); // /media/<user>/<volume>
            roots.AddRange(MountDirectories("/run/media", 2));
            roots.AddRange(MountDirectories("/Volumes", 1)); // macOS: /Volumes/<volume>
        }

        return roots;
    }

    // The directories <paramref name="levels"/> levels below <paramref name="parent"/> (the volumes themselves).
    private static IEnumerable<string> MountDirectories(string parent, int levels)
    {
        try
        {
            var level = Directory.EnumerateDirectories(parent);
            return levels <= 1 ? level.ToList() : level.SelectMany(d => MountDirectories(d, levels - 1)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // Looks at one root with a time limit; a hanging probe is abandoned (it ends by itself later).
    private async Task<IBootDrive?> ProbeAsync(string root, CancellationToken ct)
    {
        var probe = Task.Run(() => Probe(root), CancellationToken.None);
        var finished = await Task.WhenAny(probe, Task.Delay(_probeLimit, ct));
        ct.ThrowIfCancellationRequested();
        return finished == probe ? await probe : null;
    }

    private static IBootDrive? Probe(string root)
    {
        try
        {
            var info = Path.Combine(root, InfoFile);
            if (!File.Exists(info))
            {
                return null;
            }

            using var stream = File.OpenRead(info);
            var buffer = new byte[4096]; // the real file is about 200 bytes
            var n = stream.Read(buffer, 0, buffer.Length);
            return ParseInfo(System.Text.Encoding.UTF8.GetString(buffer, 0, n)) is { } id ? new DirectoryBootDrive(root, id.Model, id.BoardId) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // not ready, not readable: not a drive we can use
        }
    }
}

/// <summary>
/// A UF2 bootloader drive that is a directory of the file system.
/// </summary>
/// <param name="root">The directory (mount point).</param>
/// <param name="model">Model from INFO_UF2.TXT.</param>
/// <param name="boardId">Board-ID from INFO_UF2.TXT.</param>
/// <param name="openFile">Opens the target file for writing; null = a write-through <see cref="FileStream"/> (tests inject failing streams).</param>
public sealed class DirectoryBootDrive(string root, string model, string boardId, Func<string, Stream>? openFile = null) : IBootDrive
{
    // One UF2 block: the bootloader restarts as soon as it has received the last one.
    private const int BlockSize = 512;

    /// <inheritdoc />
    public string Path => root;

    /// <inheritdoc />
    public string Model => model;

    /// <inheritdoc />
    public string BoardId => boardId;

    /// <inheritdoc />
    public bool IsPresent()
    {
        try
        {
            return File.Exists(System.IO.Path.Combine(root, Uf2BootDrives.InfoFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task CopyAsync(string fileName, byte[] image, CancellationToken ct)
    {
        // never a path from outside: the file lands in the root of this drive and nowhere else
        if (fileName.Length == 0 || fileName != System.IO.Path.GetFileName(fileName))
        {
            throw new ArgumentException("the file name must be a plain name", nameof(fileName));
        }

        ct.ThrowIfCancellationRequested(); // the last point where a cancel is honoured: after this the file is written completely
        var written = false; // the last block was handed to the file system: the bootloader may reboot from now on
        try
        {
            await using var stream = (openFile ?? OpenWriteThrough)(System.IO.Path.Combine(root, fileName));
            var head = Math.Max(0, image.Length - BlockSize);
            await stream.WriteAsync(image.AsMemory(0, head), CancellationToken.None);
            // From the moment the last block is written, the drive may vanish at any time (reboot of the bootloader): the write of that
            // block itself, the flush, the close and every directory update of the file system can then fail with an I/O error.
            written = true;
            await stream.WriteAsync(image.AsMemory(head), CancellationToken.None);
            await stream.FlushAsync(CancellationToken.None);
            (stream as FileStream)?.Flush(true); // fsync of the real file
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // an error from the last block on may just be the vanished drive; the caller decides by the version check
            throw new BootDriveCopyException(ex.Message, written, ex);
        }
    }

    // The real file: write-through, so a block is on the drive when its write returns.
    private static Stream OpenWriteThrough(string path) =>
        new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
}
