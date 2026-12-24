// Tests of the real boot drive locator and the directory drive, on temporary directories that play the part of drives.

using BleSnifferStudio.Firmware;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class FirmwareDriveTests : IDisposable
{
    private const string Info = "UF2 Bootloader 0.2.13-42-g82464f9-dirty lib/nrfx (v2.0.0)\r\nModel: nRF52840 MDK USB Dongle\r\nBoard-ID: nRF52840-Dongle-v1\r\nDate: Feb  3 2020\r\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bss-drives-" + Guid.NewGuid().ToString("N"));

    public FirmwareDriveTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Drive(string name, string? info = Info)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        if (info is not null)
        {
            File.WriteAllText(Path.Combine(dir, "INFO_UF2.TXT"), info);
        }

        return dir;
    }

    // A fake sysfs with one USB device directory (idVendor/idProduct files); returns the sysfs root.
    private string Sysfs(string vendor, string product)
    {
        var dev = Path.Combine(_root, "sys", "1-1");
        Directory.CreateDirectory(dev);
        File.WriteAllText(Path.Combine(dev, "idVendor"), vendor + "\n");
        File.WriteAllText(Path.Combine(dev, "idProduct"), product + "\n");
        return Path.Combine(_root, "sys");
    }

    [Fact]
    public async Task ABootloaderIsVisibleByItsLabelOrItsUsbIds()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the visibility probe is Linux only");
        var nothing = Path.Combine(_root, "missing");
        Assert.False(await new Uf2BootDrives(null, null, nothing, nothing).BootloaderVisibleAsync(default));

        var label = Path.Combine(_root, "UF2BOOT-link");
        File.WriteAllText(label, "x");
        Assert.True(await new Uf2BootDrives(null, null, label, nothing).BootloaderVisibleAsync(default));

        Assert.True(await new Uf2BootDrives(null, null, nothing, Sysfs("2886", "f00f")).BootloaderVisibleAsync(default));
    }

    [Fact]
    public async Task OtherUsbIdsAreNotABootloader()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the visibility probe is Linux only");
        var nothing = Path.Combine(_root, "missing");
        Assert.False(await new Uf2BootDrives(null, null, nothing, Sysfs("2fe3", "0100")).BootloaderVisibleAsync(default));
    }

    [Fact]
    public async Task AnUnreadableSysfsMeansNotVisible()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && !Environment.IsPrivilegedProcess, "needs Linux and a non-root user");
        var nothing = Path.Combine(_root, "missing");
        var sys = Sysfs("2886", "f00f");
        if (!OperatingSystem.IsWindows()) // the platform analyzer cannot see the skip above
        {
            File.SetUnixFileMode(sys, UnixFileMode.None);
        }

        try
        {
            Assert.False(await new Uf2BootDrives(null, null, nothing, sys).BootloaderVisibleAsync(default));
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(sys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    [Fact]
    public void TheInfoFileIsParsedByItsLines()
    {
        Assert.Equal(("nRF52840 MDK USB Dongle", "nRF52840-Dongle-v1"), Uf2BootDrives.ParseInfo(Info));
        Assert.Null(Uf2BootDrives.ParseInfo("Model: only a model\n"));
        Assert.Null(Uf2BootDrives.ParseInfo(""));
    }

    [Fact]
    public async Task OnlyDirectoriesWithAnInfoFileAreDrives()
    {
        var uf2 = Drive("uf2");
        Drive("plain", null);
        Drive("broken", "no useful line\n");
        var locator = new Uf2BootDrives(() => [uf2, Path.Combine(_root, "plain"), Path.Combine(_root, "broken"), Path.Combine(_root, "missing")]);

        var drive = Assert.Single(await locator.FindAsync(default));

        Assert.Equal(uf2, drive.Path);
        Assert.Equal("nRF52840-Dongle-v1", drive.BoardId);
        Assert.True(drive.IsPresent());
    }

    [Fact]
    public async Task TheVolumeLabelIsNotTheCriterion()
    {
        var drive = Drive("UF2BOOT", null); // right name, no INFO_UF2.TXT
        Assert.Empty(await new Uf2BootDrives(() => [drive]).FindAsync(default));
    }

    [Fact]
    public async Task TheImageIsWrittenIntoTheRootOfTheDrive()
    {
        var dir = Drive("uf2");
        var drive = Assert.Single(await new Uf2BootDrives(() => [dir]).FindAsync(default));
        var image = SimulatedImage();

        await drive.CopyAsync("fw.uf2", image, default);

        Assert.Equal(image, await File.ReadAllBytesAsync(Path.Combine(dir, "fw.uf2")));
    }

    [Theory]
    [InlineData("../evil.uf2")]
    [InlineData("sub/fw.uf2")]
    [InlineData("")]
    public async Task APathInsteadOfAFileNameIsRefused(string name)
    {
        var drive = new DirectoryBootDrive(Drive("uf2"), "m", "b");
        await Assert.ThrowsAsync<ArgumentException>(() => drive.CopyAsync(name, SimulatedImage(), default));
    }

    [Fact]
    public async Task AMissingDriveIsACopyErrorWithNothingWritten()
    {
        var drive = new DirectoryBootDrive(Path.Combine(_root, "gone"), "m", "b");
        var error = await Assert.ThrowsAsync<BootDriveCopyException>(() => drive.CopyAsync("fw.uf2", SimulatedImage(), default));
        Assert.False(error.AllBytesWritten);
        Assert.False(drive.IsPresent());
    }

    [Fact]
    public async Task ACancelBeforeTheCopyWritesNothing()
    {
        var dir = Drive("uf2");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DirectoryBootDrive(dir, "m", "b").CopyAsync("fw.uf2", SimulatedImage(), cts.Token));
        Assert.False(File.Exists(Path.Combine(dir, "fw.uf2")));
    }

    private static byte[] SimulatedImage() => BleSnifferStudio.Simulation.SimulatedFirmware.Image("2.2.0");

    // A stream that accepts every write and fails at the n-th write, at the flush or at the close (a vfat drive that vanished).
    private sealed class FailingStream(int failOnWrite, bool failOnFlush, bool failOnDispose) : MemoryStream
    {
        private int _writes;

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
            ++_writes == failOnWrite ? throw new IOException("write failed") : base.WriteAsync(buffer, ct);

        public override Task FlushAsync(CancellationToken ct) => failOnFlush ? throw new IOException("flush failed") : base.FlushAsync(ct);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (failOnDispose)
            {
                throw new IOException("close failed");
            }
        }
    }

    private async Task<BootDriveCopyException> CopyWithFailureAsync(int failOnWrite, bool failOnFlush, bool failOnDispose)
    {
        var drive = new DirectoryBootDrive(Drive("uf2"), "m", "b", _ => new FailingStream(failOnWrite, failOnFlush, failOnDispose));
        return await Assert.ThrowsAsync<BootDriveCopyException>(() => drive.CopyAsync("fw.uf2", SimulatedImage(), default));
    }

    [Fact]
    public async Task AFailureInTheLastBlockCountsAsAllBytesWritten() => Assert.True((await CopyWithFailureAsync(2, false, false)).AllBytesWritten);

    [Fact]
    public async Task AFailureOnFlushAfterTheLastBlockCountsAsAllBytesWritten() => Assert.True((await CopyWithFailureAsync(0, true, false)).AllBytesWritten);

    [Fact]
    public async Task AFailureOnCloseAfterTheLastBlockCountsAsAllBytesWritten() => Assert.True((await CopyWithFailureAsync(0, false, true)).AllBytesWritten);

    [Fact]
    public async Task AFailureInTheMiddleOfTheImageIsNotAllBytesWritten() => Assert.False((await CopyWithFailureAsync(1, false, false)).AllBytesWritten);
}
