// The simulated world around a firmware update: stand-in release images, a release source that serves them, and the boot
// drives of the simulated dongles. Together with SimulatedDongle they make the whole update sequence run without hardware
// (tests, --simulate, UI demos).
//
// The stand-in image is a real UF2 file (so the real verification code runs on it) whose payload starts with the banner
// "SIMFW <version>"; the simulated dongle reads the new version from it.

using System.Text.Json.Nodes;
using BleSnifferStudio.Firmware;

namespace BleSnifferStudio.Simulation;

/// <summary>
/// Makes stand-in firmware images and manifests.
/// </summary>
public static class SimulatedFirmware
{
    /// <summary>
    /// Start of the payload of every stand-in image.
    /// </summary>
    public const string BannerPrefix = "SIMFW ";

    /// <summary>
    /// Number of blocks of a stand-in image (same size as a real one: 188 blocks of 256 bytes).
    /// </summary>
    public const int Blocks = 188;

    /// <summary>
    /// The stand-in image of <paramref name="version"/>.
    /// </summary>
    public static byte[] Image(string version) => Uf2Builder.Contiguous(BannerPrefix + version + "\n", Blocks);

    /// <summary>
    /// The manifest text that describes <paramref name="image"/> as firmware <paramref name="version"/>.
    /// </summary>
    public static string ManifestJson(string version, byte[] image, string minStudio = "0.5.2")
    {
        var parsed = Uf2Image.Parse(image);
        var caps = FirmwareLimits.ParseVersion(version) is { } v && v >= new Version(2, 2, 0) ? new[] { "ble", "uf2boot" } : ["ble"];
        return new JsonObject
        {
            ["schema"] = 1,
            ["name"] = FirmwareLimits.ProjectName,
            ["version"] = version,
            ["tag"] = "v" + version,
            ["board"] = FirmwareLimits.Board,
            ["bootloader"] = new JsonObject
            {
                ["model"] = "nRF52840 MDK USB Dongle", ["board_id"] = "nRF52840-Dongle-v1", ["min_version"] = "0.2.13",
            },
            ["caps"] = new JsonArray(caps.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            ["uf2"] = new JsonObject
            {
                ["file"] = $"ble-sniffer-firmware-{version}-{FirmwareLimits.Board}.uf2",
                ["size"] = image.Length,
                ["sha256"] = parsed.Sha256,
                ["family_id"] = $"0x{FirmwareLimits.FamilyId:X8}",
                ["flash_start"] = $"0x{parsed.FlashStart:X}",
                ["flash_end"] = $"0x{parsed.FlashEnd:X}",
                ["blocks"] = parsed.Blocks,
            },
            ["min_studio"] = minStudio,
            ["commit"] = new string('a', 40),
            ["built_with"] = new JsonObject { ["zephyr"] = "3.7.0", ["sdk"] = "0.16.8" },
        }.ToJsonString();
    }

    /// <summary>
    /// A verified package of the stand-in firmware <paramref name="version"/>.
    /// </summary>
    public static FirmwarePackage Package(string version)
    {
        var bytes = Image(version);
        var manifest = ReleaseManifest.Parse(ManifestJson(version, bytes));
        var image = Uf2Image.Parse(bytes);
        image.Verify(manifest);
        return new FirmwarePackage(image, manifest, manifest.Uf2File);
    }
}

/// <summary>
/// A release source with stand-in releases; counts its calls so tests can prove that nothing asks the network unasked.
/// </summary>
public sealed class SimulatedReleaseSource : IReleaseSource
{
    private readonly IReadOnlyList<(string Version, bool Prerelease)> _releases;
    private int _lists;
    private int _downloads;

    /// <summary>
    /// Creates the source; without arguments it offers 2.2.0 (stable) and 2.3.0 (pre-release).
    /// </summary>
    /// <param name="releases">Version and pre-release flag of every release.</param>
    public SimulatedReleaseSource(params (string Version, bool Prerelease)[] releases) =>
        _releases = releases.Length > 0 ? releases : [("2.2.0", false), ("2.3.0", true)];

    /// <summary>
    /// Time every call takes (a demo of a slow network).
    /// </summary>
    public TimeSpan Latency { get; set; }

    /// <summary>
    /// Every call fails like a missing connection.
    /// </summary>
    public volatile bool Offline;

    /// <summary>
    /// Number of <see cref="ListAsync"/> calls.
    /// </summary>
    public int ListCalls => Volatile.Read(ref _lists);

    /// <summary>
    /// Number of <see cref="DownloadAsync"/> calls.
    /// </summary>
    public int DownloadCalls => Volatile.Read(ref _downloads);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseInfo>> ListAsync(bool includePrereleases, CancellationToken ct)
    {
        Interlocked.Increment(ref _lists);
        await Delay(ct);
        return [.. _releases.Where(r => includePrereleases || !r.Prerelease)
            .OrderByDescending(r => FirmwareLimits.ParseVersion(r.Version))
            .Select(r => new ReleaseInfo(r.Version, r.Prerelease, DateTimeOffset.Parse("2026-12-23T12:00:00Z"), new Dictionary<string, string>()))];
    }

    /// <inheritdoc />
    public async Task<FirmwarePackage> DownloadAsync(ReleaseInfo release, CancellationToken ct)
    {
        Interlocked.Increment(ref _downloads);
        await Delay(ct);
        return SimulatedFirmware.Package(release.Version);
    }

    private async Task Delay(CancellationToken ct)
    {
        if (Offline)
        {
            throw new FirmwareException(FirmwareError.NetworkError, "Could not reach GitHub (simulated: offline).");
        }

        if (Latency > TimeSpan.Zero)
        {
            await Task.Delay(Latency, ct);
        }
    }
}

/// <summary>
/// The boot drives of simulated dongles: a dongle in its bootloader shows one drive.
/// </summary>
public sealed class SimulatedBootDrives(IReadOnlyList<SimulatedDongle> dongles) : IBootDriveLocator
{
    private readonly object _lock = new();
    private DateTime _roundStart = DateTime.MinValue;
    private DateTime _lastCall = DateTime.MinValue;
    private bool _pressed;

    /// <summary>
    /// Demo mode: this long after the first look for drives, an idle dongle whose port is closed gets its button pressed (as if
    /// the user did it when asked). Null = never; tests press the button themselves.
    /// </summary>
    public TimeSpan? AutoButton { get; set; }

    /// <summary>
    /// Simulates a headless Linux without automount: a dongle in its bootloader is visible, but no drive is mounted.
    /// </summary>
    public bool Unmounted { get; set; }

    /// <inheritdoc />
    public Task<IReadOnlyList<IBootDrive>> FindAsync(CancellationToken ct)
    {
        MaybePressButtons();
        IReadOnlyList<IBootDrive> drives = Unmounted ? [] : [.. dongles.Where(d => d.InBootloader).Select(d => new SimulatedBootDrive(d))];
        return Task.FromResult(drives);
    }

    /// <inheritdoc />
    public Task<bool> BootloaderVisibleAsync(CancellationToken ct) => Task.FromResult(Unmounted && dongles.Any(d => d.InBootloader));

    // A "round" is a series of look-ups less than 3 s apart (one flash).
    private void MaybePressButtons()
    {
        if (AutoButton is not { } after)
        {
            return;
        }

        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (now - _lastCall > TimeSpan.FromSeconds(3))
            {
                _roundStart = now;
                _pressed = false;
            }

            _lastCall = now;
            if (_pressed || now - _roundStart < after)
            {
                return;
            }

            _pressed = true; // once per round: a dongle that just came back from a flash must not be reset again
        }

        foreach (var dongle in dongles.Where(d => d.Reachable && !d.PortOpen))
        {
            dongle.PressButton();
        }
    }
}

/// <summary>
/// The boot drive of one simulated dongle.
/// </summary>
public sealed class SimulatedBootDrive(SimulatedDongle dongle) : IBootDrive
{
    /// <inheritdoc />
    public string Path => dongle.BootDrivePath;

    /// <inheritdoc />
    public string Model => dongle.BootModel;

    /// <inheritdoc />
    public string BoardId => dongle.BootBoardId;

    /// <inheritdoc />
    public bool IsPresent() => dongle.InBootloader;

    /// <inheritdoc />
    public Task CopyAsync(string fileName, byte[] image, CancellationToken ct)
    {
        dongle.ReceiveImage(image);
        return Task.CompletedTask;
    }
}
