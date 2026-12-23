// The decision of floor C: what the app does when the native window cannot be shown.

using BleSnifferStudio.App.Desktop;
using Xunit;

namespace BleSnifferStudio.App.Desktop.Tests;

public sealed class FallbackTests
{
    /// <summary>
    /// With a display and a web UI the browser is opened.
    /// </summary>
    [Fact]
    public void DisplayAndLoginLinkOpensTheBrowser()
    {
        var plan = WindowFallback.Decide("no webkit", true, ["http://localhost:8780/login?code=x"]);
        Assert.True(plan.OpenBrowser);
        Assert.Contains("no webkit", plan.Message);
        Assert.DoesNotContain("code=", plan.Message); // the one-time code is a secret
    }

    /// <summary>
    /// Without a display or without a web UI the message points to the headless program.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void OtherwiseThePlanPointsToTheCli(bool display, bool link)
    {
        var plan = WindowFallback.Decide("no window", display, link ? ["http://x/login?code=y"] : []);
        Assert.False(plan.OpenBrowser);
        Assert.Contains("ble-sniffer-studio", plan.Message);
        Assert.Contains("no window", plan.Message);
    }

    /// <summary>
    /// The message names the missing library, not the list of directories the loader searched.
    /// </summary>
    [Fact]
    public void DescribePrefersTheMissingLibraryLine()
    {
        var text = "Unable to load shared library 'Photino.Native' or one of its dependencies:\nlibwebkit2gtk-4.1.so.0: cannot open shared object file: No such file or directory\n/x/Photino.Native.so: cannot open shared object file";
        var ex = new InvalidOperationException("wrapper", new DllNotFoundException(text));
        Assert.Equal("libwebkit2gtk-4.1.so.0: cannot open shared object file: No such file or directory", DesktopApp.Describe(ex));
        Assert.Equal("boom", DesktopApp.Describe(new Exception("boom")));
    }
}

public sealed class WatchdogTests
{
    /// <summary>
    /// Without the UI the message is written once, names the docs and the address, and carries no login code.
    /// </summary>
    [Fact]
    public async Task SilentWindowGetsOneMessageWithoutLoginCode()
    {
        var lines = new List<string>();
        await WindowWatchdog.Start(new WindowHealth(), StartupLog.None, "http://127.0.0.1:8780/", TimeSpan.FromMilliseconds(20), lines.Add, CancellationToken.None);
        var message = Assert.Single(lines);
        Assert.Contains("docs/linux.md", message);
        Assert.Contains("http://127.0.0.1:8780/", message);
        Assert.DoesNotContain("code=", message);
        Assert.DoesNotContain("http://127.0.0.1:8780/login", message);
    }

    /// <summary>
    /// A rendered UI or a closed window means silence; without a listener the message has no address.
    /// </summary>
    [Fact]
    public async Task RenderedOrClosedMeansSilence()
    {
        var lines = new List<string>();
        var health = new WindowHealth();
        health.MarkRendered();
        await WindowWatchdog.Start(health, StartupLog.None, null, TimeSpan.FromMilliseconds(20), lines.Add, CancellationToken.None);
        using var closed = new CancellationTokenSource();
        closed.Cancel();
        await WindowWatchdog.Start(new WindowHealth(), StartupLog.None, null, TimeSpan.FromSeconds(30), lines.Add, closed.Token);
        Assert.Empty(lines);
        Assert.DoesNotContain("web UI is at", WindowWatchdog.Message(null));
    }
}
