// Tests of the firmware service behind the Firmware card, with the simulated release source and the simulated dongle:
// no network without a click, the opt-in check at start, download / import verification, the one-at-a-time lock, a whole flash.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public sealed class FirmwareServiceTests
{
    // Short waiting times for the flash sequence.
    private sealed class FastTimings(TimeSpan guided) : Autofac.Module
    {
        protected override void Load(ContainerBuilder builder) => builder.RegisterInstance(new FlashTimings
        {
            CommandDrive = TimeSpan.FromSeconds(1), GuidedDrive = guided, Vanish = TimeSpan.FromMilliseconds(200), Return = TimeSpan.FromSeconds(3),
            Poll = TimeSpan.FromMilliseconds(10),
        });
    }

    private static Task<HostRig> RigAsync(bool checkOnStart = false, TimeSpan? guided = null) => HostRig.StartAsync(tweak: s =>
    {
        s.DataDir = Directory.CreateTempSubdirectory("bss-fw-").FullName;
        s.Firmware.CheckOnStart = checkOnStart;
    }, modules: new FastTimings(guided ?? TimeSpan.FromSeconds(3)));

    private static IFirmwareAccess Service(HostRig rig) => rig.App.Container.Resolve<IFirmwareAccess>();

    private static SimulatedReleaseSource Releases(HostRig rig) => (SimulatedReleaseSource)rig.App.Container.Resolve<IReleaseSource>();

    private static SimulatedBootDrives Drives(HostRig rig) => (SimulatedBootDrives)rig.App.Container.Resolve<IBootDriveLocator>();

    private static async Task<FirmwareRunView> FinishedRunAsync(IFirmwareAccess service)
    {
        Assert.True(await Polling.UntilAsync(() => service.View().Run is { Running: false }, 15000), "the flash did not finish");
        return service.View().Run!;
    }

    [Fact]
    public async Task NothingTouchesTheNetworkUnlessTheUserAsks()
    {
        await using var rig = await RigAsync();
        var service = Service(rig);

        _ = service.View();
        await Task.Delay(300);

        Assert.Equal(0, Releases(rig).ListCalls);
        Assert.Equal(0, Releases(rig).DownloadCalls);
        var view = service.View();
        Assert.Null(view.Check);
        Assert.Equal("2.1.0", Assert.Single(view.Dongles).Version);
    }

    [Fact]
    public async Task TheOptedInCheckAtStartAsksOnceAndNeverFlashes()
    {
        await using var rig = await RigAsync(checkOnStart: true);

        // the result is stored a moment after the release list was asked for: wait for it, then count the calls
        Assert.True(await Polling.UntilAsync(() => Service(rig).View().Check is not null));
        Assert.Equal(1, Releases(rig).ListCalls);
        Assert.Equal(0, Releases(rig).DownloadCalls);
        Assert.Equal(0, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task PreReleasesAppearOnlyWhenTheOptionIsOn()
    {
        await using var rig = await RigAsync();
        var service = Service(rig);

        await service.CheckAsync();
        Assert.Equal(["2.2.0"], service.View().Check!.Releases.Select(r => r.Version));

        rig.App.Container.Resolve<Settings>().Firmware.Prereleases = true;
        await service.CheckAsync();
        Assert.Equal(["2.3.0", "2.2.0"], service.View().Check!.Releases.Select(r => r.Version));
        Assert.True(service.View().Check!.Releases[0].Prerelease);
    }

    [Fact]
    public async Task AnOfflineCheckIsAMessageNotAnException()
    {
        await using var rig = await RigAsync();
        Releases(rig).Offline = true;

        var outcome = await Service(rig).CheckAsync();

        Assert.False(outcome.Ok);
        Assert.Contains("Could not reach GitHub", outcome.Message);
        Assert.Contains("local .uf2", outcome.Hint);
        Assert.Contains("Could not reach", Service(rig).View().Check!.Message);
    }

    [Fact]
    public async Task ADownloadIsStoredAndOffered()
    {
        await using var rig = await RigAsync();
        var service = Service(rig);
        await service.CheckAsync();

        var outcome = await service.DownloadAsync("2.2.0");

        Assert.True(outcome.Ok, outcome.Message);
        var package = Assert.Single(service.View().Packages);
        Assert.Equal("2.2.0", package.Id);
        Assert.True(File.Exists(package.Path));
        Assert.True(service.View().Check!.Releases[0].Downloaded);
        Assert.Equal(1, Releases(rig).DownloadCalls);
    }

    [Fact]
    public async Task AVersionTheCheckDidNotFindIsRefused()
    {
        await using var rig = await RigAsync();
        var outcome = await Service(rig).DownloadAsync("9.9.9");
        Assert.False(outcome.Ok);
        Assert.Equal(0, Releases(rig).DownloadCalls);
    }

    public static TheoryData<string, byte[], bool> LocalFiles => new()
    {
        { "good", Uf2Builder.Contiguous("X", 10), true },
        { "wrong family", Uf2Builder.Contiguous("X", 10, family: 0x12345678), false },
        { "starts at zero", Uf2Builder.Contiguous("X", 10, start: 0), false },
        { "above the limit", Uf2Builder.Contiguous("X", 10, start: 0xAD000), false },
        { "partly above the limit", Uf2Builder.Contiguous("X", 10, start: 0xAD000 - 5 * 256), false },
        { "not a multiple of 512", new byte[700], false },
        { "empty", [], false },
        { "over 1 MiB", new byte[FirmwareLimits.MaxImageBytes + 512], false },
    };

    [Theory]
    [MemberData(nameof(LocalFiles))]
    public async Task ALocalFileIsAcceptedOnlyWhenItPassesTheChecks(string why, byte[] bytes, bool accepted)
    {
        Assert.True(why.Length > 0);
        await using var rig = await RigAsync();
        var service = Service(rig);

        var outcome = await service.ImportAsync("my firmware.uf2", new MemoryStream(bytes));

        Assert.Equal(accepted, outcome.Ok);
        Assert.Equal(accepted ? 1 : 0, service.View().Packages.Count);
        if (accepted)
        {
            var package = service.View().Packages[0];
            Assert.Equal("local file", package.Source);
            Assert.Null(package.Version);
            Assert.Equal("firmware.uf2", package.FileName); // a name with a space is not passed on to the drive as it is
            Assert.Contains(package.Sha256, outcome.Message);
        }
        else
        {
            Assert.NotNull(outcome.Hint);
        }

        Assert.Equal(0, Releases(rig).ListCalls);
    }

    [Fact]
    public async Task ACheckedDownloadedAndConfirmedFlashRunsTheWholeSequence()
    {
        await using var rig = await RigAsync();
        var service = Service(rig);
        Drives(rig).AutoButton = TimeSpan.FromMilliseconds(150); // the "user" presses the button
        await service.CheckAsync();
        await service.DownloadAsync("2.2.0");
        var id = service.View().Dongles[0].Id;

        Assert.True(service.StartFlash(id, "2.2.0").Ok);
        var run = await FinishedRunAsync(service);

        Assert.Null(run.Failure);
        Assert.Equal("2.2.0", run.Result!.NewVersion);
        Assert.Contains(run.Steps, s => s.Step == FlashStep.WaitingForButton);
        Assert.Equal("2.2.0", service.View().Dongles[0].Version);
        Assert.True(service.View().Dongles[0].SupportsCommand);
        Assert.False(service.View().Busy);
        Assert.Contains(rig.App.Container.Resolve<ActivityLog>().Lines(), l => l.Contains("firmware:") && l.Contains("now runs 2.2.0"));
    }

    // Flashes 2.2.0 onto the first dongle with a dongle that stays away; returns the finished run.
    private static async Task<FirmwareRunView> NoReturnRunAsync(HostRig rig, IFirmwareAccess service, string? versionAfter = null)
    {
        rig.Dongle.NeverReturns = true;
        rig.Dongle.VersionAfterFlash = versionAfter;
        Drives(rig).AutoButton = TimeSpan.FromMilliseconds(150);
        await service.CheckAsync();
        await service.DownloadAsync("2.2.0");
        Assert.True(service.StartFlash(service.View().Dongles[0].Id, "2.2.0").Ok);
        return await FinishedRunAsync(service);
    }

    [Fact]
    public async Task TheRunRemembersOldAndExpectedVersionAndTheLogNamesTheStepOfAFailure()
    {
        await using var rig = await RigAsync();
        var run = await NoReturnRunAsync(rig, Service(rig));

        Assert.Equal(FirmwareError.NoReturn, run.Failure!.Code);
        Assert.Equal(("2.1.0", "2.2.0"), (run.OldVersion, run.ExpectedVersion));
        Assert.Null(run.Late);
        Assert.Contains(rig.App.Container.Resolve<ActivityLog>().Lines(), l => l.Contains("failed at step WaitingForDongle"));
    }

    [Fact]
    public async Task ADongleThatComesBackLateWithTheExpectedVersionTurnsTheFailureIntoASuccess()
    {
        await using var rig = await RigAsync();
        var service = Service(rig);
        await NoReturnRunAsync(rig, service);

        rig.Dongle.Replug(); // the user unplugs and plugs it in again

        Assert.True(await Polling.UntilAsync(() => service.View().Run!.Late is not null, 15000), "the late return was not noticed");
        var run = service.View().Run!;
        Assert.Equal(new FirmwareLateView("2.2.0", true), run.Late);
        Assert.Contains(rig.App.Container.Resolve<ActivityLog>().Lines(), l => l.Contains("came back late and runs 2.2.0"));
    }

    [Fact]
    public async Task ADongleThatComesBackLateWithAnotherVersionIsReportedAsMismatch()
    {
        await using var rig = await RigAsync();
        var service = Service(rig);
        await NoReturnRunAsync(rig, service, versionAfter: "2.1.0"); // the dongle comes back, but not with the new image

        rig.Dongle.Replug();

        Assert.True(await Polling.UntilAsync(() => service.View().Run!.Late is not null, 15000));
        Assert.Equal(new FirmwareLateView("2.1.0", false), service.View().Run!.Late);
    }

    [Fact]
    public async Task OnlyOneOperationRunsAtATimeAndACancelFreesTheLock()
    {
        await using var rig = await RigAsync(guided: TimeSpan.FromSeconds(10));
        var service = Service(rig);
        await service.CheckAsync();
        await service.DownloadAsync("2.2.0");
        var id = service.View().Dongles[0].Id;

        Assert.True(service.StartFlash(id, "2.2.0").Ok); // nobody presses the button: it waits
        Assert.True(await Polling.UntilAsync(() => service.View().Run!.Current == FlashStep.WaitingForButton));

        Assert.False(service.StartFlash(id, "2.2.0").Ok);
        Assert.False((await service.CheckAsync()).Ok);
        Assert.False((await service.DownloadAsync("2.2.0")).Ok);
        Assert.False((await service.ImportAsync("a.uf2", new MemoryStream(Uf2Builder.Contiguous("X", 2)))).Ok);
        Assert.True(service.View().Busy);

        service.CancelFlash();
        var run = await FinishedRunAsync(service);

        Assert.Equal(FirmwareError.Cancelled, run.Failure!.Code);
        Assert.Equal(0, rig.Dongle.Flashes);
        Assert.False(service.View().Busy);
        Assert.True((await service.CheckAsync()).Ok);
    }

    [Fact]
    public async Task AFailureCarriesItsHintAndTheDongleIsBack()
    {
        await using var rig = await RigAsync(guided: TimeSpan.FromMilliseconds(300));
        var service = Service(rig);
        await service.CheckAsync();
        await service.DownloadAsync("2.2.0");

        service.StartFlash(service.View().Dongles[0].Id, "2.2.0"); // the button is never pressed
        var run = await FinishedRunAsync(service);

        Assert.Equal(FirmwareError.NoDrive, run.Failure!.Code);
        Assert.Contains("Press the button", run.Failure.Hint);
        Assert.True(await Polling.UntilAsync(() => service.View().Dongles[0].Link == "connected"));
    }

    [Fact]
    public async Task ABootloaderThatIsNotMountedIsReportedWithAMountHintAndTheSavedFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the saved-file sentence is for the other systems");
        await using var rig = await RigAsync(guided: TimeSpan.FromMilliseconds(300));
        Drives(rig).Unmounted = true;
        var service = Service(rig);
        await service.CheckAsync();
        await service.DownloadAsync("2.2.0");

        service.StartFlash(service.View().Dongles[0].Id, "2.2.0"); // the simulated 2.1.0 dongle has no command: guided path
        Assert.True(await Polling.UntilAsync(() => service.View().Run is { } r && r.Steps.Any(st => st.Step == FlashStep.WaitingForButton)));
        rig.Dongle.PressButton(); // the dongle is in its bootloader now, but the simulated system mounts nothing
        var run = await FinishedRunAsync(service);

        Assert.Equal(FirmwareError.DriveNotMounted, run.Failure!.Code);
        Assert.Contains("not mounted", run.Failure.Message);
        Assert.Contains("automount rule", run.Failure.Hint);
        Assert.DoesNotContain("Press the button", run.Failure.Hint);
    }

    [Fact]
    public async Task AnUnknownDongleOrFileStartsNothingAndKeepsTheLockFree()
    {
        await using var rig = await RigAsync();
        var service = Service(rig);

        Assert.False(service.StartFlash("nope", "2.2.0").Ok);
        Assert.False(service.StartFlash(service.View().Dongles[0].Id, "2.2.0").Ok);
        Assert.False(service.View().Busy);
        Assert.Equal(0, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task TheUpdateIsNotReachableOverMcp()
    {
        await using var rig = await RigAsync();
        var tools = (await rig.RpcAsync("tools/list"))["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.DoesNotContain(tools, t => t.Contains("firmware", StringComparison.OrdinalIgnoreCase) || t.Contains("flash", StringComparison.OrdinalIgnoreCase)
            || t.Contains("bootloader", StringComparison.OrdinalIgnoreCase));
        var status = (await rig.CallAsync("status")).Payload.ToJsonString();
        Assert.DoesNotContain("firmware_update", status);
    }
}
