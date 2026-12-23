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
