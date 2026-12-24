// The firmware update behind the Firmware card: check, download, import, flash.
//
// Rules this class adds on top of the flash sequence (see FirmwareFlasher for the safety checks of the sequence itself):
//  * the network is only used by CheckAsync and DownloadAsync, i.e. when the user presses a button, and by one check at start
//    when the user opted in to it; nothing here ever flashes by itself;
//  * one firmware operation at a time (a semaphore, not just a disabled button);
//  * the flash target is a dongle id of the engine and a package this service verified itself: no path or address of the
//    client is ever used, a local file arrives as a byte stream with a size cap;
//  * a flash runs in the background on its own token, so a closed browser tab cannot interrupt it half way;
//  * every step is written to the activity feed and the log (no secrets involved).

using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.Link;
using BleSnifferStudio.UI;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// Implements <see cref="IFirmwareAccess"/>.
/// </summary>
/// <param name="settings">Live settings (the pre-release and check-on-start options).</param>
/// <param name="engine">The engine with the dongles.</param>
/// <param name="source">Where releases come from.</param>
/// <param name="locator">Finds the bootloader drives.</param>
/// <param name="store">The folder of stored releases.</param>
/// <param name="activity">The activity feed of the status page.</param>
/// <param name="log">Logger.</param>
/// <param name="timings">Waiting times of the flash sequence; null = the real ones.</param>
public sealed class FirmwareService(Settings settings, SnifferEngine engine, IReleaseSource source, IBootDriveLocator locator, FirmwareStore store,
    ActivityLog activity, ILogger log, FlashTimings? timings = null) : IFirmwareAccess
{
    private readonly object _lock = new();
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly Dictionary<string, FirmwarePackage> _packages = [];
    private bool _storeLoaded;
    private FirmwareCheckView? _check;
    private List<ReleaseInfo> _releases = [];
    private RunState? _run;
    private CancellationTokenSource? _flashCts;

    // The state of the running or last flash (guarded by _lock).
    private sealed class RunState(string dongleId, string packageId, string? oldVersion, string? expectedVersion)
    {
        public string? OldVersion { get; } = oldVersion;
        public string? ExpectedVersion { get; } = expectedVersion;
        public FirmwareLateView? Late { get; set; }
        public string DongleId { get; } = dongleId;
        public string PackageId { get; } = packageId;
        public bool Running { get; set; } = true;
        public List<FlashProgress> Steps { get; } = [];
        public FirmwareFailureView? Failure { get; set; }
        public FlashResult? Result { get; set; }
    }

    /// <summary>
    /// Starts the one check the user opted in to (<c>firmware.check_on_start</c>); does nothing when the option is off.
    /// Errors are logged only.
    /// </summary>
    public void CheckAtStart()
    {
        if (settings.Firmware.CheckOnStart)
        {
            _ = Task.Run(() => CheckAsync());
        }
    }

    /// <inheritdoc />
    public FirmwareView View()
    {
        lock (_lock)
        {
            LoadStore();
            var dongles = engine.Units.Select(u => new FirmwareDongleView(u.Id, u.Spec.Label, u.Link.Port, u.Link.FwVersion, u.Link.State,
                u.Link.SupportsBootloaderCommand, u.Running)).ToList();
            var check = _check is null ? null : _check with
            {
                Releases = [.. _check.Releases.Select(r => r with { Downloaded = _packages.ContainsKey(r.Version) })],
            };
            NoteLateReturn();
            var run = _run is null ? null : new FirmwareRunView(_run.DongleId, _run.PackageId, _run.Running, [.. _run.Steps],
                _run.Running ? _run.Steps.LastOrDefault()?.Step : null, _run.Failure, _run.Result, _run.OldVersion, _run.ExpectedVersion, _run.Late);
            return new FirmwareView(dongles, StudioInfo.Version, settings.Firmware.Prereleases, check, [.. _packages.Values.Select(ToView).OrderByDescending(p => p.Version)], run,
                _busy.CurrentCount == 0, store.Root);
        }
    }

    // A flash that ended with "the dongle did not come back" is revisited whenever the view is built (the card asks a few times
    // per second, so no thread of our own is needed): once the dongle of that run is connected with a version, the late outcome
    // is recorded. Called with the lock held.
    private void NoteLateReturn()
    {
        if (_run is not { Running: false, Late: null, Failure.Code: FirmwareError.NoReturn } run
            || engine.Units.FirstOrDefault(u => u.Id == run.DongleId) is not { } unit
            || unit.Link.State != LinkStates.Connected || unit.Link.FwVersion is not { } version)
        {
            return;
        }

        var matches = run.ExpectedVersion is null ? version != run.OldVersion : version == run.ExpectedVersion;
        run.Late = new FirmwareLateView(version, matches);
        activity.AddLine($"firmware: dongle {run.DongleId} came back late and runs {version} (was {run.OldVersion ?? "unknown"}, expected {run.ExpectedVersion ?? "a local file"})"
            + (matches ? "" : ": the update did not take effect"));
    }

    /// <inheritdoc />
    public async Task<FirmwareOutcome> CheckAsync(CancellationToken ct = default)
    {
        if (!await _busy.WaitAsync(0, CancellationToken.None))
        {
            return Busy();
        }

        try
        {
            var releases = await source.ListAsync(settings.Firmware.Prereleases, ct);
            var message = releases.Count == 0
                ? "No firmware release found."
                : $"{releases[0].Version} is the newest release{(releases[0].Prerelease ? " (pre-release)" : "")}.";
            lock (_lock)
            {
                _releases = [.. releases];
                _check = new FirmwareCheckView(DateTimeOffset.UtcNow, [.. releases.Select(r => new FirmwareReleaseView(r.Version, r.Prerelease, false))],
                    message, releases.Count == 0 ? Hints.Of(FirmwareError.NoRelease) : null);
            }

            activity.AddLine("firmware: " + message);
            return new FirmwareOutcome(releases.Count > 0, message, releases.Count == 0 ? Hints.Of(FirmwareError.NoRelease) : null);
        }
        catch (FirmwareException ex)
        {
            lock (_lock)
            {
                _check = new FirmwareCheckView(DateTimeOffset.UtcNow, [], ex.Message, ex.Hint);
            }

            activity.AddLine("firmware: check failed: " + ex.Message);
            log.LogWarning("firmware check failed: {Message}", ex.Message);
            return new FirmwareOutcome(false, ex.Message, ex.Hint);
        }
        finally
        {
            _busy.Release();
        }
    }

    /// <inheritdoc />
    public async Task<FirmwareOutcome> DownloadAsync(string version, CancellationToken ct = default)
    {
        if (!await _busy.WaitAsync(0, CancellationToken.None))
        {
            return Busy();
        }

        try
        {
            ReleaseInfo? release;
            lock (_lock)
            {
                release = _releases.FirstOrDefault(r => r.Version == version);
            }

            if (release is null)
            {
                return new FirmwareOutcome(false, $"Version {version} was not found by the last check.", "Press Check for updates first.");
            }

            var package = await source.DownloadAsync(release, ct);
            var path = store.Save(package);
            lock (_lock)
            {
                _packages[version] = package with { SavedPath = path };
            }

            activity.AddLine($"firmware: downloaded {version}, verified, saved to {path}");
            return new FirmwareOutcome(true, $"Downloaded and verified {version}. Saved as {path}.");
        }
        catch (FirmwareException ex)
        {
            activity.AddLine("firmware: download failed: " + ex.Message);
            log.LogWarning("firmware download failed: {Message}", ex.Message);
            return new FirmwareOutcome(false, ex.Message, ex.Hint);
        }
        catch (IOException ex)
        {
            return new FirmwareOutcome(false, $"The file could not be saved ({ex.Message}).", "Check the free space and the folder permissions.");
        }
        finally
        {
            _busy.Release();
        }
    }

    /// <inheritdoc />
    public async Task<FirmwareOutcome> ImportAsync(string fileName, Stream content, CancellationToken ct = default)
    {
        if (!await _busy.WaitAsync(0, CancellationToken.None))
        {
            return Busy();
        }

        try
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int n;
            while ((n = await content.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > FirmwareLimits.MaxImageBytes)
                {
                    throw new FirmwareException(FirmwareError.ImageInvalid, "The firmware file is not valid (it is larger than 1 MiB).");
                }
            }

            var image = Uf2Image.Parse(buffer.ToArray()); // structure, family id and address range, as for a download
            var name = Path.GetFileName(fileName);
            var safeName = name.EndsWith(".uf2", StringComparison.OrdinalIgnoreCase) && name.Length <= 100 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? name : "firmware.uf2";
            var package = new FirmwarePackage(image, null, safeName);
            lock (_lock)
            {
                _packages[LocalId(image)] = package;
            }

            activity.AddLine($"firmware: local file {safeName} accepted ({image.Blocks} blocks, SHA-256 {image.Sha256[..12]}...)");
            return new FirmwareOutcome(true, $"The file {safeName} is a valid image for this dongle (SHA-256 {image.Sha256}). Compare the hash with the one the publisher gives.");
        }
        catch (FirmwareException ex)
        {
            activity.AddLine("firmware: local file refused: " + ex.Message);
            return new FirmwareOutcome(false, ex.Message, "Nothing was written. Use a .uf2 file made for this dongle.");
        }
        finally
        {
            _busy.Release();
        }
    }

    /// <inheritdoc />
    public FirmwareOutcome StartFlash(string dongleId, string packageId)
    {
        if (!_busy.Wait(0))
        {
            return Busy();
        }

        FirmwarePackage? package;
        lock (_lock)
        {
            package = _packages.GetValueOrDefault(packageId);
        }

        var unit = engine.Units.FirstOrDefault(u => u.Id == dongleId);
        if (package is null || unit is null)
        {
            _busy.Release();
            return new FirmwareOutcome(false, "The dongle or the firmware file is not known (any more).", "Reload the page and choose again.");
        }

        var state = new RunState(dongleId, packageId, unit.Link.FwVersion, package.ExpectedVersion);
        var cts = new CancellationTokenSource();
        lock (_lock)
        {
            _run = state;
            _flashCts = cts;
        }

        activity.AddLine($"firmware: flashing {package.ExpectedVersion ?? "a local file"} onto dongle {dongleId}");
        _ = Task.Run(() => RunFlashAsync(unit, package, state, cts));
        return new FirmwareOutcome(true, "Flashing started.");
    }

    /// <inheritdoc />
    public void CancelFlash()
    {
        lock (_lock)
        {
            _flashCts?.Cancel();
        }
    }

    // ", or copy <saved file> to it by hand" (empty when no copy of the file is kept).
    private static string CopyByHand(FirmwarePackage package) => package.SavedPath is { } path ? $", or copy {path} to it by hand" : "";

    // The background half of a flash; whatever happens, the lock is released and the result is recorded.
    private async Task RunFlashAsync(DongleUnit unit, FirmwarePackage package, RunState state, CancellationTokenSource cts)
    {
        var flasher = new FirmwareFlasher(locator, engine, timings, log);
        try
        {
            var result = await flasher.RunAsync(unit, package, p => Record(state, p), cts.Token);
            lock (_lock)
            {
                state.Result = result;
            }

            activity.AddLine($"firmware: dongle {unit.Id} now runs {result.NewVersion} (was {result.OldVersion ?? "unknown"}), flash finished successfully");
        }
        catch (FirmwareException ex)
        {
            var hint = ex.Hint + (OperatingSystem.IsWindows() ? "" : ex.Code switch
            {
                FirmwareError.NoDrive => " On this system the drive must be mounted by the desktop" + CopyByHand(package) + ".",
                FirmwareError.DriveNotMounted => package.SavedPath is { } saved ? $" Or copy {saved} to the drive by hand." : "",
                _ => "",
            });
            lock (_lock)
            {
                state.Failure = new FirmwareFailureView(ex.Code, ex.Message, hint);
            }

            activity.AddLine($"firmware: flashing dongle {unit.Id} failed at step {StepOf(state)}: {ex.Message}");
            log.LogWarning("firmware flash failed: {Code} {Message}", ex.Code, ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_lock)
            {
                state.Failure = new FirmwareFailureView(FirmwareError.CopyFailed, "The update stopped unexpectedly: " + ex.Message, "Check the dongle; replug it if it does not come back.");
            }

            activity.AddLine($"firmware: flashing dongle {unit.Id} stopped unexpectedly at step {StepOf(state)}: {ex.Message}");
            log.LogError(ex, "firmware flash crashed");
        }
        finally
        {
            lock (_lock)
            {
                state.Running = false;
                _flashCts = null;
            }

            cts.Dispose();
            _busy.Release();
        }
    }

    // The step a run had reached (the last one reported), for the activity log.
    private string StepOf(RunState state)
    {
        lock (_lock)
        {
            return state.Steps.LastOrDefault()?.Step.ToString() ?? "start";
        }
    }

    private void Record(RunState state, FlashProgress progress)
    {
        lock (_lock)
        {
            state.Steps.Add(progress);
        }

        activity.AddLine("firmware: " + progress.Text);
    }

    // The stored releases are loaded once (the folder is only changed by this service).
    private void LoadStore()
    {
        if (_storeLoaded)
        {
            return;
        }

        _storeLoaded = true;
        foreach (var version in store.Versions())
        {
            if (store.Load(version) is { } package)
            {
                _packages.TryAdd(version, package);
            }
        }
    }

    private static string LocalId(Uf2Image image) => "local-" + image.Sha256[..8];

    private FirmwarePackageView ToView(FirmwarePackage p)
    {
        var id = p.Manifest?.Version ?? LocalId(p.Image);
        return new FirmwarePackageView(id, p.Manifest?.Version, p.Manifest is null ? "local file" : "downloaded", p.FileName,
            p.Image.Sha256, p.Image.Blocks, $"0x{p.Image.FlashStart:X}-0x{p.Image.FlashEnd:X}", p.SavedPath, p.Manifest?.HasCommand ?? false);
    }

    private static FirmwareOutcome Busy() => new(false, "Another firmware operation is running.", Hints.Of(FirmwareError.Busy));
}
