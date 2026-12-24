// Command line parsing and the startup log of the desktop shell.

using BleSnifferStudio.App.Desktop;
using Xunit;

namespace BleSnifferStudio.App.Desktop.Tests;

public sealed class DesktopOptionsTests
{
    /// <summary>
    /// Every flag of the Windows app is understood.
    /// </summary>
    [Fact]
    public void ParsesAllFlags()
    {
        var o = DesktopOptions.Parse(["--simulate", "--config", "/etc/x.toml", "--port", "/dev/ttyACM0", "--no-mcp", "--startup-log", "/tmp/s.log"]);
        Assert.Equal(new DesktopOptions(true, "/etc/x.toml", "/dev/ttyACM0", true, "/tmp/s.log"), o);
    }

    /// <summary>
    /// No arguments: everything off.
    /// </summary>
    [Fact]
    public void EmptyCommandLineIsTheDefault() => Assert.Equal(new DesktopOptions(false, null, null, false, null), DesktopOptions.Parse([]));

    /// <summary>
    /// A flag without a value counts as absent; unknown arguments are ignored.
    /// </summary>
    [Fact]
    public void MissingValueAndUnknownArgumentsAreIgnored()
    {
        var o = DesktopOptions.Parse(["--bogus", "--config"]);
        Assert.Null(o.ConfigPath);
    }

    /// <summary>
    /// The startup log appends lines, is disabled without a path, and a bad path never throws.
    /// </summary>
    [Fact]
    public void StartupLogAppendsAndNeverThrows()
    {
        var path = Path.Combine(Path.GetTempPath(), "bss-startup-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            var log = StartupLog.At(path);
            log.Write("startup");
            log.Write("window-shown");
            Assert.True(log.Enabled);
            Assert.Equal(["startup", "window-shown"], File.ReadAllLines(path));
        }
        finally
        {
            File.Delete(path);
        }

        Assert.False(StartupLog.At(null).Enabled);
        StartupLog.None.Write("x");
        StartupLog.At("/proc/not-writable/x.log").Write("x"); // no exception
    }

    /// <summary>
    /// A second holder of the lock is refused until the first one lets go.
    /// </summary>
    [Fact]
    public void SecondInstanceIsRefusedUntilTheFirstEnds()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bss-lock-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var first = SingleInstance.TryAcquire(dir))
            {
                Assert.NotNull(first);
                Assert.Null(SingleInstance.TryAcquire(dir));
            }

            using var again = SingleInstance.TryAcquire(dir);
            Assert.NotNull(again);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
