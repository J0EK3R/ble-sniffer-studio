// The real process runner against /bin/sh: exit codes, standard input, a missing program and a program that keeps running.

using BleSnifferStudio.App.Desktop.Unix;
using Xunit;

namespace BleSnifferStudio.App.Desktop.Tests;

public sealed class ProcessRunnerTests
{
    private static ProcessCall Sh(string script, string? stdin = null) => new("/bin/sh", ["-c", script], stdin);

    /// <summary>
    /// The exit code and the standard error come back; the text for the standard input arrives at the program.
    /// </summary>
    [Fact]
    public async Task ReportsExitCodeAndErrorAndFeedsStdin()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "needs /bin/sh");
        var runner = new ProcessRunner();
        var ok = await runner.RunAsync(Sh("test \"$(cat)\" = secret", "secret"), TimeSpan.FromSeconds(10));
        Assert.True(ok.Succeeded);
        var failed = await runner.RunAsync(Sh("echo broken >&2; exit 3"), TimeSpan.FromSeconds(10));
        Assert.False(failed.Succeeded);
        Assert.Equal(3, failed.ExitCode);
        Assert.Equal("broken", failed.Error);
    }

    /// <summary>
    /// A program that does not exist is "not started", not an exception.
    /// </summary>
    [Fact]
    public async Task MissingProgramIsNotStarted()
    {
        var result = await new ProcessRunner().RunAsync(new ProcessCall("/nonexistent/tool", []), TimeSpan.FromSeconds(5));
        Assert.False(result.Started);
        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Error);
    }

    /// <summary>
    /// A program that is still running after the wait counts as started (file managers and clipboard owners stay alive) and is left alone.
    /// </summary>
    [Fact]
    public async Task StillRunningCountsAsStarted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "needs /bin/sh");
        var result = await new ProcessRunner().RunAsync(Sh("sleep 2"), TimeSpan.FromMilliseconds(200));
        Assert.True(result.Succeeded);
    }
}
