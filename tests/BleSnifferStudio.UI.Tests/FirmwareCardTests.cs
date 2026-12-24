// Component tests of the Firmware card with a scripted IFirmwareAccess: what it shows, that nothing happens without a click,
// the two-step confirmation, the progress and every error with its hint.

using BleSnifferStudio.Firmware;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

public sealed class FirmwareCardTests : BunitContext
{
    // A scripted service: the tests change its view and read what the card asked for.
    private sealed class FakeFirmware : IFirmwareAccess
    {
        public FirmwareView Current { get; set; } = new([Dongle("d1", "2.1.0")], "0.6.0", false, null, [], null, false, "/data/firmware");

        public int Views { get; private set; }

        public int Checks { get; private set; }

        public List<string> Downloads { get; } = [];

        public List<(string Dongle, string Package)> Flashes { get; } = [];

        public List<string> Imports { get; } = [];

        public bool Cancelled { get; private set; }

        public FirmwareView View()
        {
            Views++;
            return Current;
        }

        public Task<FirmwareOutcome> CheckAsync(CancellationToken ct = default)
        {
            Checks++;
            Current = Current with
            {
                Check = new FirmwareCheckView(DateTimeOffset.UtcNow, [new("2.3.0", true, false), new("2.2.0", false, false)], "2.3.0 is the newest release (pre-release).", null),
            };
            return Task.FromResult(new FirmwareOutcome(true, "checked"));
        }

        public Task<FirmwareOutcome> DownloadAsync(string version, CancellationToken ct = default)
        {
            Downloads.Add(version);
            Current = Current with { Packages = [Package(version)], Check = Current.Check! with { Releases = [.. Current.Check.Releases.Select(r => r with { Downloaded = r.Version == version }) ] } };
            return Task.FromResult(new FirmwareOutcome(true, $"Downloaded and verified {version}."));
        }

        public Task<FirmwareOutcome> ImportAsync(string fileName, Stream content, CancellationToken ct = default)
        {
            Imports.Add(fileName);
            Current = Current with { Packages = [new FirmwarePackageView("local-abcd1234", null, "local file", "firmware.uf2", new string('a', 64), 3, "0x1000-0x1300", null, false)] };
            return Task.FromResult(new FirmwareOutcome(true, "The file is valid."));
        }

        public FirmwareOutcome StartFlash(string dongleId, string packageId)
        {
            Flashes.Add((dongleId, packageId));
            return new FirmwareOutcome(true, "Flashing started.");
        }

        public void CancelFlash() => Cancelled = true;
    }

    private static FirmwareDongleView Dongle(string id, string version, string link = "connected", bool command = false) =>
        new(id, "", "SIM0", version, link, command, false);

    private static FirmwarePackageView Package(string version) =>
        new(version, version, "downloaded", $"fw-{version}.uf2", new string('b', 64), 188, "0x1000-0xCC00", $"/data/firmware/{version}/fw.uf2", true);

    private async Task<(IRenderedComponent<FirmwareCard> Cut, FakeFirmware Fake)> RenderAsync(FakeFirmware? fake = null, int refreshMs = 3_600_000)
    {
        var rig = await EngineRig.CreateAsync();
        fake ??= new FakeFirmware();
        Services.AddLocalization().AddSingleton(new StudioContext(rig.Engine, new ActivityLog(), new StudioInfoView(null, false, "x", rig.Dir, null), null, null,
            RefreshMs: refreshMs, Firmware: fake));
        JSInterop.Mode = JSRuntimeMode.Loose;
        return (Render<FirmwareCard>(), fake);
    }

    [Fact]
    public async Task RenderingShowsTheInstalledVersionAndUsesNoNetwork()
    {
        var (cut, fake) = await RenderAsync();

        Assert.Contains("2.1.0", cut.Find("tr[data-dongle=d1]").TextContent);
        Assert.Contains("not checked", cut.Markup);
        Assert.Equal(0, fake.Checks);
        Assert.Empty(fake.Downloads);
        Assert.Empty(fake.Flashes);
    }

    [Fact]
    public async Task WithoutAServiceTheCardSaysSo()
    {
        var rig = await EngineRig.CreateAsync();
        Services.AddLocalization().AddSingleton(new StudioContext(rig.Engine, new ActivityLog(), new StudioInfoView(null, false, "x", rig.Dir, null), null, null));
        JSInterop.Mode = JSRuntimeMode.Loose;
        Assert.Contains("not available in this session", Render<FirmwareCard>().Markup);
    }

    [Fact]
    public async Task SeveralDonglesGetOneRowEach()
    {
        var fake = new FakeFirmware { Current = new FakeFirmware().Current with { Dongles = [Dongle("d1", "2.1.0"), Dongle("d2", "2.2.0", command: true)] } };
        var (cut, _) = await RenderAsync(fake);

        Assert.Equal(2, cut.FindAll("tr[data-dongle]").Count);
        Assert.Contains("by command", cut.Find("tr[data-dongle=d2]").TextContent);
        Assert.Contains("press the button once", cut.Find("tr[data-dongle=d1]").TextContent);
    }

    [Fact]
    public async Task CheckShowsTheReleasesAndFlagsOutdatedDongles()
    {
        var (cut, fake) = await RenderAsync();

        cut.Find("button.primary").Click();

        Assert.Equal(1, fake.Checks);
        Assert.Contains("2.3.0", cut.Find("#firmware-check").TextContent);
        Assert.Contains("pre-release", cut.Markup);
        Assert.Contains("update available", cut.Find("tr[data-dongle=d1]").TextContent);
        Assert.Equal(2, cut.FindAll("table[aria-label='firmware releases'] tbody tr").Count);
    }

    [Fact]
    public async Task ADownloadMakesTheFileAvailableAndFlashNeedsTwoClicks()
    {
        var (cut, fake) = await RenderAsync();
        var flash = () => cut.FindAll("tr[data-dongle=d1] button").First(b => b.TextContent.StartsWith("Flash"));
        Assert.True(flash().HasAttribute("disabled")); // no file yet
        Assert.Contains("Download a release", flash().GetAttribute("title"));

        cut.Find("button.primary").Click(); // check
        cut.FindAll("table[aria-label='firmware releases'] button").First(b => b.TextContent == "Download").Click();
        Assert.Equal(["2.3.0"], fake.Downloads);
        Assert.False(flash().HasAttribute("disabled"));

        flash().Click();
        Assert.Empty(fake.Flashes); // the first click only asks
        Assert.Contains("stopped and saved", cut.Find("#firmware-confirm").TextContent);
        Assert.Contains("other dongles keep capturing", cut.Find("#firmware-confirm").TextContent);
        Assert.Contains("press the button", cut.Find("#firmware-confirm").TextContent);

        cut.Find("#firmware-confirm button.primary").Click();
        Assert.Equal([("d1", "2.3.0")], fake.Flashes);
        Assert.Empty(cut.FindAll("#firmware-confirm"));
    }

    [Fact]
    public async Task CancelInTheConfirmationFlashesNothing()
    {
        var fake = new FakeFirmware { Current = new FakeFirmware().Current with { Packages = [Package("2.2.0")] } };
        var (cut, _) = await RenderAsync(fake);

        cut.FindAll("tr[data-dongle=d1] button").First().Click();
        cut.FindAll("#firmware-confirm button").First(b => b.TextContent == "Cancel").Click();

        Assert.Empty(fake.Flashes);
        Assert.Empty(cut.FindAll("#firmware-confirm"));
    }

    [Fact]
    public async Task ACommandDongleIsToldItNeedsNoButton()
    {
        var fake = new FakeFirmware { Current = new FakeFirmware().Current with { Dongles = [Dongle("d1", "2.2.0", command: true)], Packages = [Package("2.3.0")] } };
        var (cut, _) = await RenderAsync(fake);

        cut.FindAll("tr[data-dongle=d1] button").First().Click();

        Assert.Contains("by command", cut.Find("#firmware-confirm").TextContent);
        Assert.DoesNotContain("press the button on the dongle once", cut.Find("#firmware-confirm").TextContent);
    }

    [Fact]
    public async Task BusyDisablesEveryAction()
    {
        var fake = new FakeFirmware { Current = new FakeFirmware().Current with { Busy = true, Packages = [Package("2.2.0")] } };
        var (cut, _) = await RenderAsync(fake);

        Assert.True(cut.Find("button.primary").HasAttribute("disabled")); // check
        Assert.True(cut.Find("tr[data-dongle=d1] button").HasAttribute("disabled"));
        Assert.Contains("Another firmware operation", cut.Find("tr[data-dongle=d1] button").GetAttribute("title"));
        Assert.True(cut.Find("#firmware-file").HasAttribute("disabled"));
    }

    [Fact]
    public async Task ADisconnectedDongleCannotBeFlashed()
    {
        var fake = new FakeFirmware { Current = new FakeFirmware().Current with { Dongles = [Dongle("d1", "2.1.0", "disconnected")], Packages = [Package("2.2.0")] } };
        var (cut, _) = await RenderAsync(fake);

        Assert.True(cut.Find("tr[data-dongle=d1] button").HasAttribute("disabled"));
        Assert.Contains("not connected", cut.Find("tr[data-dongle=d1] button").GetAttribute("title"));
    }

    [Fact]
    public async Task ALocalFileIsReadInPiecesAndHandedToTheService()
    {
        var (cut, fake) = await RenderAsync();
        var content = new byte[40_000]; // three pieces of 16 KiB
        JSInterop.Setup<FirmwareCard.FilePick?>("studio.pickFile", "firmware-file").SetResult(new FirmwareCard.FilePick("my.uf2", content.Length));
        var offsets = new List<long>();
        JSInterop.Setup<string>("studio.readChunk", i => { offsets.Add((long)i.Arguments[1]!); return true; })
            .SetResult(Convert.ToBase64String(new byte[16 * 1024]));
        JSInterop.SetupVoid("studio.clearFile", "firmware-file").SetVoidResult();

        cut.Find("#firmware-file").Change("C:\\fakepath\\my.uf2");

        cut.WaitForAssertion(() => Assert.Equal(["my.uf2"], fake.Imports));
        Assert.Equal([0L, 16384L, 32768L], offsets);
        Assert.Contains("The file is valid", cut.Find("#firmware-message").TextContent);
        Assert.Contains("local file", cut.Markup);
    }

    [Fact]
    public async Task ALocalFileOverOneMebibyteIsRefusedWithoutReadingIt()
    {
        var (cut, fake) = await RenderAsync();
        JSInterop.Setup<FirmwareCard.FilePick?>("studio.pickFile", "firmware-file").SetResult(new FirmwareCard.FilePick("big.uf2", 2_000_000));
        JSInterop.SetupVoid("studio.clearFile", "firmware-file").SetVoidResult();

        cut.Find("#firmware-file").Change("x");

        cut.WaitForAssertion(() => Assert.Contains("larger than 1 MiB", cut.Find("#firmware-message").TextContent));
        Assert.Empty(fake.Imports);
    }

    private static FirmwareRunView Run(bool running, FlashStep[] steps, FirmwareFailureView? failure = null, FlashResult? result = null) =>
        new("d1", "2.2.0", running, [.. steps.Select(s => new FlashProgress(s, s == FlashStep.WaitingForButton ? "Press the button on the dongle once." : s + " text"))],
            running ? steps[^1] : null, failure, result);

    [Fact]
    public async Task TheGuidedStepShowsItsInstructionAndCancelIsPossibleBeforeTheCopy()
    {
        var fake = new FakeFirmware();
        fake.Current = fake.Current with { Busy = true, Run = Run(true, [FlashStep.Checking, FlashStep.StoppingCapture, FlashStep.WaitingForButton]) };
        var (cut, _) = await RenderAsync(fake);

        Assert.Contains("Press the button on the dongle once.", cut.Find("#firmware-run").TextContent);
        var cancel = cut.Find("#firmware-run button");
        Assert.False(cancel.HasAttribute("disabled"));
        cancel.Click();
        Assert.True(fake.Cancelled);
    }

    [Fact]
    public async Task CancelIsDisabledOnceTheCopyHasStarted()
    {
        var fake = new FakeFirmware();
        fake.Current = fake.Current with { Busy = true, Run = Run(true, [FlashStep.Checking, FlashStep.Copying]) };
        var (cut, _) = await RenderAsync(fake);

        Assert.True(cut.Find("#firmware-run button").HasAttribute("disabled"));
    }

    [Fact]
    public async Task ASuccessShowsTheNewVersionInTheTableAndTheSummary()
    {
        var fake = new FakeFirmware();
        var (cut, _) = await RenderAsync(fake, refreshMs: 30);
        Assert.Contains("2.1.0", cut.Find("tr[data-dongle=d1]").TextContent);

        fake.Current = fake.Current with
        {
            Dongles = [Dongle("d1", "2.2.0", command: true)],
            Run = Run(false, [FlashStep.Checking, FlashStep.Done], result: new FlashResult("2.1.0", "2.2.0", true, true)),
        };
        // the refresh tick of the card picks the new state up by itself
        cut.WaitForAssertion(() => Assert.Contains("2.2.0", cut.Find("tr[data-dongle=d1]").TextContent));
        var text = cut.Find("#firmware-run").TextContent;
        Assert.Contains("now runs firmware 2.2.0 (was 2.1.0)", text);
        Assert.Contains("recording that was running has been saved", text);
    }

    [Fact]
    public async Task EveryErrorCodeShowsItsMessageAndHint()
    {
        foreach (var code in Enum.GetValues<FirmwareError>())
        {
            var fake = new FakeFirmware();
            fake.Current = fake.Current with { Run = Run(false, [FlashStep.Checking], new FirmwareFailureView(code, $"message of {code}", Hints.Of(code))) };
            using var context = new BunitContext();
            var rig = await EngineRig.CreateAsync();
            context.Services.AddLocalization().AddSingleton(new StudioContext(rig.Engine, new ActivityLog(), new StudioInfoView(null, false, "x", rig.Dir, null), null, null, RefreshMs: 3_600_000, Firmware: fake));
            context.JSInterop.Mode = JSRuntimeMode.Loose;

            var text = context.Render<FirmwareCard>().Find("#firmware-run").TextContent;

            Assert.Contains($"message of {code}", text);
            Assert.Contains(Hints.Of(code), text);
            await rig.DisposeAsync();
        }
    }

    [Fact]
    public async Task ASuccessIsAProminentStatusBannerAboveTheSteps()
    {
        var fake = new FakeFirmware();
        fake.Current = fake.Current with { Run = Run(false, [FlashStep.Checking, FlashStep.Done], result: new FlashResult("2.2.0", "2.2.1", true, false)) with { DongleId = "d2", OldVersion = "2.2.0", ExpectedVersion = "2.2.1" } };
        var (cut, _) = await RenderAsync(fake);

        var banner = cut.Find("#firmware-result");
        Assert.Equal("status", banner.GetAttribute("role"));
        Assert.Contains("Update successful: dongle d2 now runs firmware 2.2.1 (was 2.2.0)", banner.TextContent);
        Assert.Contains("ok", banner.ClassList);
        Assert.True(cut.Markup.IndexOf("firmware-result", StringComparison.Ordinal) < cut.Markup.IndexOf("<ol", StringComparison.Ordinal));
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "studio.scrollToId");
    }

    [Fact]
    public async Task ALocalFileSuccessNamesTheReportedVersion()
    {
        var fake = new FakeFirmware();
        fake.Current = fake.Current with { Run = Run(false, [FlashStep.Done], result: new FlashResult("2.2.0", "2.2.1", false, false)) with { OldVersion = "2.2.0" } };
        var (cut, _) = await RenderAsync(fake);

        var banner = cut.Find("#firmware-result");
        Assert.Contains("reports firmware 2.2.1 (was 2.2.0)", banner.TextContent);
        Assert.Contains("ok", banner.ClassList);
    }

    [Fact]
    public async Task AFailureIsAnAlertBannerAndDismissHidesItUntilTheNextFlash()
    {
        var fake = new FakeFirmware();
        fake.Current = fake.Current with { Run = Run(false, [FlashStep.Checking], new FirmwareFailureView(FirmwareError.NoReturn, "The dongle did not come back within 30 s.", Hints.Of(FirmwareError.NoReturn))) };
        var (cut, _) = await RenderAsync(fake);

        var banner = cut.Find("#firmware-result");
        Assert.Equal("alert", banner.GetAttribute("role"));
        Assert.Contains("Update failed: The dongle did not come back", banner.TextContent);
        Assert.Contains("this result updates by itself", banner.TextContent);

        cut.Find("#firmware-result button").Click();
        Assert.Empty(cut.FindAll("#firmware-result"));
    }

    [Fact]
    public async Task ALateReturnTurnsTheFailureIntoASuccessOrAMismatch()
    {
        var fake = new FakeFirmware();
        var failure = new FirmwareFailureView(FirmwareError.NoReturn, "The dongle did not come back within 30 s.", "Replug.");
        fake.Current = fake.Current with { Run = Run(false, [FlashStep.Checking], failure) with { OldVersion = "2.2.0", ExpectedVersion = "2.2.1" } };
        var (cut, _) = await RenderAsync(fake, refreshMs: 30);
        Assert.Equal("alert", cut.Find("#firmware-result").GetAttribute("role"));

        fake.Current = fake.Current with { Run = fake.Current.Run! with { Late = new FirmwareLateView("2.2.1", true) } };
        cut.WaitForAssertion(() => Assert.Contains("came back after replugging and now runs firmware 2.2.1 (was 2.2.0)", cut.Find("#firmware-result").TextContent));
        Assert.Equal("status", cut.Find("#firmware-result").GetAttribute("role"));

        fake.Current = fake.Current with { Run = fake.Current.Run! with { Late = new FirmwareLateView("2.2.0", false) } };
        cut.WaitForAssertion(() => Assert.Contains("runs firmware 2.2.0, not the expected 2.2.1", cut.Find("#firmware-result").TextContent));
        Assert.Equal("alert", cut.Find("#firmware-result").GetAttribute("role"));
    }

    [Fact]
    public async Task NoBannerWhileAFlashIsRunning()
    {
        var fake = new FakeFirmware();
        fake.Current = fake.Current with { Busy = true, Run = Run(true, [FlashStep.Checking]) };
        var (cut, _) = await RenderAsync(fake);

        Assert.Empty(cut.FindAll("#firmware-result"));
    }
}
