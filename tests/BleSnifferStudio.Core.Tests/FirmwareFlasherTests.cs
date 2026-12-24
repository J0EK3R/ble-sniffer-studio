// Tests of the flash sequence against the simulated dongle and simulated boot drives: both entry paths, every error code
// of the sequence, cancellation, and the guarantee that other dongles and a failed flash leave things usable.

using BleSnifferStudio.Engine;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.Link;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class FirmwareFlasherTests : IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _rigs = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var rig in _rigs)
        {
            await rig.DisposeAsync();
        }
    }

    // A locator that adds fake drives to the simulated ones.
    private sealed class ExtraDrives(IBootDriveLocator inner) : IBootDriveLocator
    {
        public List<IBootDrive> Extra { get; } = [];

        // the extra drives show up together with the drive of the dongle
        public bool WithSimDrive { get; set; }

        public int AppearAfterCalls { get; set; }

        // the simulated drives are not seen (a bootloader that is running but not mounted)
        public bool HideSimDrives { get; set; }

        // what BootloaderVisibleAsync answers
        public bool Visible { get; set; }

        public Task<bool> BootloaderVisibleAsync(CancellationToken ct) => Task.FromResult(Visible);

        private int _calls;

        public async Task<IReadOnlyList<IBootDrive>> FindAsync(CancellationToken ct)
        {
            _calls++;
            var drives = HideSimDrives ? [] : (await inner.FindAsync(ct)).ToList();
            if (_calls > AppearAfterCalls && (!WithSimDrive || drives.Count > 0))
            {
                drives.AddRange(Extra);
            }

            return drives;
        }
    }

    private sealed class FakeDrive(string path, string model = "nRF52840 MDK USB Dongle", string board = "nRF52840-Dongle-v1") : IBootDrive
    {
        public string Path => path;

        public string Model => model;

        public string BoardId => board;

        public bool IsPresent() => true;

        public Task CopyAsync(string fileName, byte[] image, CancellationToken ct) => throw new InvalidOperationException("a fake drive must never be written");
    }

    private static FlashTimings Fast => new()
    {
        CommandDrive = TimeSpan.FromSeconds(2), GuidedDrive = TimeSpan.FromSeconds(3), Vanish = TimeSpan.FromMilliseconds(300),
        Return = TimeSpan.FromSeconds(3), Poll = TimeSpan.FromMilliseconds(10),
    };

    private async Task<(EngineRig Rig, ExtraDrives Locator, FirmwareFlasher Flasher)> SetupAsync(string version, string caps)
    {
        var rig = await EngineRig.CreateAsync(version: version);
        _rigs.Add(rig);
        rig.Dongle.Caps = caps;
        await rig.Engine.Primary.DisconnectAsync();
        rig.Engine.Primary.Connect();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Settled));
        var locator = new ExtraDrives(new SimulatedBootDrives([rig.Dongle]));
        return (rig, locator, new FirmwareFlasher(locator, rig.Engine, Fast));
    }

    // Collects progress and presses the button as soon as the sequence asks for it.
    private sealed class Progress(SimulatedDongle? presser = null)
    {
        public List<FlashProgress> Steps { get; } = [];

        public void Report(FlashProgress p)
        {
            lock (Steps)
            {
                Steps.Add(p);
            }

            if (p.Step == FlashStep.WaitingForButton && presser is not null)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(50);
                    presser.PressButton();
                });
            }
        }

        public FlashStep[] Kinds()
        {
            lock (Steps)
            {
                return [.. Steps.Select(s => s.Step)];
            }
        }
    }

    private static Task<FlashResult> Run(FirmwareFlasher flasher, EngineRig rig, Progress progress, string version = "2.3.0", CancellationToken ct = default) =>
        flasher.RunAsync(rig.Engine.Primary, SimulatedFirmware.Package(version), progress.Report, ct);

    private static async Task<FirmwareError> FailureOf(Task task) => (await Assert.ThrowsAsync<FirmwareException>(() => task)).Code;

    [Fact]
    public async Task TheCommandPathFlashesWithoutTheButtonAndRestoresCapture()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        var unit = rig.Engine.Primary;
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        var progress = new Progress();

        var result = await Run(flasher, rig, progress);

        Assert.Equal(new FlashResult("2.2.0", "2.3.0", true, false), result);
        Assert.Equal([FlashStep.Checking, FlashStep.StoppingCapture, FlashStep.EnteringBootloader, FlashStep.Copying, FlashStep.WaitingForDongle,
            FlashStep.CheckingVersion, FlashStep.Done], progress.Kinds());
        Assert.Contains("bootloader uf2", rig.Dongle.Sent);
        Assert.Equal(1, rig.Dongle.Flashes);
        Assert.True(await Polling.UntilAsync(() => unit.Settled && unit.Running && rig.Dongle.Running));
        Assert.Equal("ble", rig.Dongle.Mode);
    }

    [Fact]
    public async Task TheGuidedPathWaitsForTheButton()
    {
        var (rig, _, flasher) = await SetupAsync("2.1.0", "ble");
        var progress = new Progress(rig.Dongle);

        var result = await Run(flasher, rig, progress, "2.2.0");

        Assert.Equal("2.2.0", result.NewVersion);
        Assert.Contains(FlashStep.WaitingForButton, progress.Kinds());
        Assert.DoesNotContain("bootloader uf2", rig.Dongle.Sent);
        Assert.Equal("ble,uf2boot", rig.Dongle.Caps);
    }

    [Fact]
    public async Task ADongleThatIgnoresTheResetFallsBackToTheGuidedStep()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.IgnoreResetMagic = true;
        var progress = new Progress(rig.Dongle);

        var result = await Run(flasher, rig, progress);

        Assert.Equal("2.3.0", result.NewVersion);
        var button = progress.Steps.Single(s => s.Step == FlashStep.WaitingForButton);
        Assert.Contains("did not enter the bootloader", button.Text);
    }

    [Fact]
    public async Task ARejectedCommandFallsBackToTheGuidedStep()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.Caps = "ble"; // the link learned uf2boot at the handshake, the firmware answers "unknown command" now
        var progress = new Progress(rig.Dongle);

        var result = await Run(flasher, rig, progress);

        Assert.Equal("2.3.0", result.NewVersion);
        Assert.Contains("refused the bootloader command", progress.Steps.Single(x => x.Step == FlashStep.WaitingForButton).Text);
    }

    [Fact]
    public async Task ARunningRecordingIsStoppedFirst()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        rig.Engine.RecordStart("before-flash", "pcapng");
        var progress = new Progress();

        var result = await Run(flasher, rig, progress);

        Assert.True(result.RecordingStopped);
        Assert.Null(rig.Engine.Status()["recording"]);
        Assert.Equal(FlashStep.StoppingRecording, progress.Kinds()[1]);
    }

    [Fact]
    public async Task NoButtonPressMeansNoDriveAndTheDongleIsBack()
    {
        var (rig, _, flasher) = await SetupAsync("2.1.0", "ble");

        Assert.Equal(FirmwareError.NoDrive, await FailureOf(Run(flasher, rig, new Progress())));
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Link.State == LinkStates.Connected)); // never left released
        Assert.Equal(0, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task ADriveOfAnotherBoardIsNeverWritten()
    {
        var (rig, _, flasher) = await SetupAsync("2.1.0", "ble");
        rig.Dongle.BootBoardId = "Some-Other-Board";

        Assert.Equal(FirmwareError.WrongBoard, await FailureOf(Run(flasher, rig, new Progress(rig.Dongle))));
        Assert.Equal(0, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task TwoNewDrivesAreAmbiguous()
    {
        var (rig, locator, flasher) = await SetupAsync("2.1.0", "ble");
        locator.Extra.Add(new FakeDrive("FAKE:1"));
        locator.WithSimDrive = true; // not there at the start, new together with the dongle's drive

        Assert.Equal(FirmwareError.AmbiguousDrive, await FailureOf(Run(flasher, rig, new Progress(rig.Dongle))));
        Assert.Equal(0, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task ADriveOfThisModelThatIsAlreadyThereRefusesTheStart()
    {
        var (rig, locator, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        locator.Extra.Add(new FakeDrive("FAKE:1"));

        Assert.Equal(FirmwareError.DriveAlreadyPresent, await FailureOf(Run(flasher, rig, new Progress())));
        Assert.DoesNotContain("bootloader uf2", rig.Dongle.Sent); // nothing was touched
        Assert.Equal(LinkStates.Connected, rig.Engine.Primary.Link.State);
    }

    [Fact]
    public async Task AForeignDriveThatIsAlreadyThereIsIgnored()
    {
        var (rig, locator, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        locator.Extra.Add(new FakeDrive("FAKE:other", "Feather nRF52840", "Feather-Board"));

        var result = await Run(flasher, rig, new Progress());

        Assert.Equal("2.3.0", result.NewVersion);
    }

    [Fact]
    public async Task AFailedCopyKeepsTheDongleInTheBootloaderAndRetryable()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.FailNextCopy = true;

        Assert.Equal(FirmwareError.CopyFailed, await FailureOf(Run(flasher, rig, new Progress())));
        Assert.True(rig.Dongle.InBootloader);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Link.State != LinkStates.Released)); // the supervisor retries by itself
    }

    [Fact]
    public async Task ADriveThatVanishesDuringTheCopyIsAnInterruption()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.VanishDuringCopy = true;

        Assert.Equal(FirmwareError.CopyInterrupted, await FailureOf(Run(flasher, rig, new Progress())));
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Link.State != LinkStates.Released));
    }

    [Fact]
    public async Task AnErrorAtTheEndOfACompleteCopyIsSuccess()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.ErrorAfterCompleteCopy = true;

        var result = await Run(flasher, rig, new Progress());

        Assert.Equal("2.3.0", result.NewVersion);
        Assert.True(result.VersionVerified);
    }

    [Fact]
    public async Task AnErrorAfterACompleteCopyWithoutAReturnIsNoReturnNotACopyFailure()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.ErrorAfterCompleteCopy = true;
        rig.Dongle.NeverReturns = true;

        Assert.Equal(FirmwareError.NoReturn, await FailureOf(flasher.RunAsync(rig.Engine.Primary, SimulatedFirmware.Package("2.3.0"), new Progress().Report, CancellationToken.None)));
    }

    // A flasher that tells the user after 500 ms without a port (the real time is 10 s).
    private static FirmwareFlasher WithHint(EngineRig rig, ExtraDrives locator) => new(locator, rig.Engine, new FlashTimings
    {
        CommandDrive = TimeSpan.FromSeconds(2), GuidedDrive = TimeSpan.FromSeconds(3), Vanish = TimeSpan.FromMilliseconds(300),
        Return = TimeSpan.FromSeconds(2), ReplugHint = TimeSpan.FromMilliseconds(500), Poll = TimeSpan.FromMilliseconds(10),
    });

    [Fact]
    public async Task AfterTheDriveVanishedWithoutAPortTheUserIsToldThatReplugIsSafe()
    {
        var (rig, locator, _) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.NeverReturns = true;
        var progress = new Progress();

        Assert.Equal(FirmwareError.NoReturn, await FailureOf(WithHint(rig, locator).RunAsync(rig.Engine.Primary, SimulatedFirmware.Package("2.3.0"), progress.Report, CancellationToken.None)));

        var waiting = progress.Steps.Where(s => s.Step == FlashStep.WaitingForDongle).ToList();
        Assert.Equal(2, waiting.Count);
        Assert.Contains("safe now to unplug", waiting[1].Text);
    }

    [Fact]
    public async Task WhileTheDriveIsStillThereNoReplugHintIsGiven()
    {
        var (rig, locator, _) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.StayInBootloader = true; // the drive does not vanish after the copy
        var progress = new Progress();

        Assert.Equal(FirmwareError.NoReturn, await FailureOf(WithHint(rig, locator).RunAsync(rig.Engine.Primary, SimulatedFirmware.Package("2.3.0"), progress.Report, CancellationToken.None)));

        Assert.DoesNotContain(progress.Steps, s => s.Text.Contains("safe now"));
    }

    [Fact]
    public async Task AWrongVersionAfterFlashingIsReported()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.VersionAfterFlash = "9.9.9";

        var error = await Assert.ThrowsAsync<FirmwareException>(() => Run(flasher, rig, new Progress()));

        Assert.Equal(FirmwareError.WrongVersion, error.Code);
        Assert.Contains("9.9.9", error.Message);
        Assert.Contains("2.3.0", error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADongleThatDoesNotComeBackIsNoReturn(bool stayInBootloader)
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.StayInBootloader = stayInBootloader;
        rig.Dongle.NeverReturns = !stayInBootloader;

        Assert.Equal(FirmwareError.NoReturn, await FailureOf(Run(flasher, rig, new Progress())));
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Link.State != LinkStates.Released)); // retries until the dongle shows up
        if (!stayInBootloader)
        {
            // it shows up later: the unit connects again by itself
            rig.Dongle.Replug();
            Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Link.State == LinkStates.Connected));
        }
    }

    [Fact]
    public async Task NoReturnAfterACommandEntryTellsToReplugWithoutVirtualMachineWording()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.NeverReturns = true;

        var error = await Assert.ThrowsAsync<FirmwareException>(() => Run(flasher, rig, new Progress()));

        Assert.Equal(FirmwareError.NoReturn, error.Code);
        Assert.Equal(Hints.ReplugAfterCommand, error.Hint);
        Assert.DoesNotContain("virtual machine", error.Hint);
    }

    [Fact]
    public async Task NoReturnAfterTheButtonEntryKeepsTheGenericHintWithTheVirtualMachineNoteLast()
    {
        var (rig, _, flasher) = await SetupAsync("2.1.0", "ble");
        rig.Dongle.NeverReturns = true;

        var error = await Assert.ThrowsAsync<FirmwareException>(() => Run(flasher, rig, new Progress(rig.Dongle)));

        Assert.Equal(FirmwareError.NoReturn, error.Code);
        Assert.Equal(Hints.Of(FirmwareError.NoReturn), error.Hint);
        Assert.EndsWith(Hints.VirtualMachineNote, error.Hint);
    }

    [Theory]
    [InlineData("nRF52840 MDK USB Dongle", "nRF52840-Dongle-v1")]
    [InlineData("Makerdiary nRF52840 MDK USB Dongle", "nRF52840-MDK-USB-DONGLE")]
    public async Task BothBootloaderIdentitiesAreFlashedEvenWhenTheManifestNamesOnlyTheFirst(string model, string board)
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.BootModel = model;
        rig.Dongle.BootBoardId = board;

        var result = await Run(flasher, rig, new Progress());

        Assert.Equal("2.3.0", result.NewVersion);
        Assert.Equal(1, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task AnIdentityOfTheManifestAcceptedListIsFlashed()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.BootModel = "Some Future Dongle";
        rig.Dongle.BootBoardId = "future-board";
        var package = SimulatedFirmware.Package("2.3.0");
        var json = System.Text.Json.Nodes.JsonNode.Parse(package.Manifest!.Json)!.AsObject();
        json["bootloader"]!.AsObject()["accepted"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
        {
            ["model"] = "Some Future Dongle", ["board_id"] = "future-board",
        });
        var widened = package with { Manifest = ReleaseManifest.Parse(json.ToJsonString()) };

        await flasher.RunAsync(rig.Engine.Primary, widened, new Progress().Report, default);

        Assert.Equal(1, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task ADriveOfEitherIdentityThatIsAlreadyThereRefusesTheStart()
    {
        var (rig, locator, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        locator.Extra.Add(new FakeDrive("FAKE:1", "Makerdiary nRF52840 MDK USB Dongle", "nRF52840-MDK-USB-DONGLE"));

        Assert.Equal(FirmwareError.DriveAlreadyPresent, await FailureOf(Run(flasher, rig, new Progress())));
        Assert.DoesNotContain("bootloader uf2", rig.Dongle.Sent);
    }

    [Fact]
    public async Task AnUnknownIdentityIsWrongBoardAndNamesTheDrive()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        rig.Dongle.BootModel = "Another Board";
        rig.Dongle.BootBoardId = "other-id";

        var error = await Assert.ThrowsAsync<FirmwareException>(() => Run(flasher, rig, new Progress()));

        Assert.Equal(FirmwareError.WrongBoard, error.Code);
        Assert.Contains("Another Board / other-id", error.Message);
        Assert.Equal(0, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task ABootloaderThatIsRunningButNotMountedFailsAtOnceWithoutTheButtonText()
    {
        var (rig, locator, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        locator.HideSimDrives = true;
        locator.Visible = true;
        var progress = new Progress();

        Assert.Equal(FirmwareError.DriveNotMounted, await FailureOf(Run(flasher, rig, progress)));

        Assert.DoesNotContain(FlashStep.WaitingForButton, progress.Kinds());
        Assert.DoesNotContain(progress.Steps, p => p.Text.Contains("Press the button") || p.Text.Contains("did not enter the bootloader"));
    }

    [Fact]
    public async Task WithoutAVisibleBootloaderTheCommandPathFallsBackToTheButtonText()
    {
        var (rig, locator, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        locator.HideSimDrives = true;
        var progress = new Progress();

        Assert.Equal(FirmwareError.NoDrive, await FailureOf(Run(flasher, rig, progress)));

        Assert.Contains(progress.Steps, p => p.Text.Contains("did not enter the bootloader by itself") && p.Text.Contains("Press the button"));
    }

    [Fact]
    public async Task AGuidedWaitThatEndsWithAVisibleBootloaderIsNotMounted()
    {
        var (rig, locator, flasher) = await SetupAsync("2.1.0", "ble");
        locator.HideSimDrives = true;
        locator.Visible = true;

        Assert.Equal(FirmwareError.DriveNotMounted, await FailureOf(Run(flasher, rig, new Progress(rig.Dongle))));
    }

    [Fact]
    public async Task CancellingWhileWaitingForTheButtonTouchesNothing()
    {
        var (rig, _, flasher) = await SetupAsync("2.1.0", "ble");
        using var cts = new CancellationTokenSource();
        var progress = new Progress();

        var run = Run(flasher, rig, progress, ct: cts.Token);
        Assert.True(await Polling.UntilAsync(() => progress.Kinds().Contains(FlashStep.WaitingForButton)));
        await cts.CancelAsync();

        Assert.Equal(FirmwareError.Cancelled, await FailureOf(run));
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Link.State == LinkStates.Connected));
        Assert.Equal(0, rig.Dongle.Flashes);
    }

    [Fact]
    public async Task ADamagedImageIsRefusedBeforeTheDongleIsTouched()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        var good = SimulatedFirmware.Package("2.3.0");
        var bytes = (byte[])good.Image.Bytes.Clone();
        bytes[1000] ^= 0xFF;
        var damaged = good with { Image = Uf2Image.Parse(bytes) };

        var error = await Assert.ThrowsAsync<FirmwareException>(() => flasher.RunAsync(rig.Engine.Primary, damaged, _ => { }, default));

        Assert.Equal(FirmwareError.HashMismatch, error.Code);
        Assert.DoesNotContain("bootloader uf2", rig.Dongle.Sent);
        Assert.Equal(LinkStates.Connected, rig.Engine.Primary.Link.State);
    }

    [Fact]
    public async Task ALocalFileHasNoExpectedVersionAndStillFlashes()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        var local = new FirmwarePackage(Uf2Image.Parse(SimulatedFirmware.Image("2.4.0")), null, "mine.uf2");

        var result = await flasher.RunAsync(rig.Engine.Primary, local, _ => { }, default);

        Assert.Equal("2.4.0", result.NewVersion);
        Assert.False(result.VersionVerified);
    }

    [Fact]
    public async Task ADongleThatIsNotConnectedIsNotReady()
    {
        var (rig, _, flasher) = await SetupAsync("2.2.0", "ble,uf2boot");
        await rig.Engine.Primary.DisconnectAsync();

        Assert.Equal(FirmwareError.NotReady, await FailureOf(Run(flasher, rig, new Progress())));
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Primary.Link.State != LinkStates.Released)); // restored by the finally block
    }

    [Fact]
    public async Task TheOtherDonglesOfARigAreNotTouched()
    {
        var rig = await MultiRig.CreateAsync(2);
        _rigs.Add(rig);
        var d1 = rig.Set.Dongles[0];
        var d2 = rig.Set.Dongles[1];
        var locator = new SimulatedBootDrives(rig.Set.Dongles);
        var flasher = new FirmwareFlasher(locator, rig.Engine, Fast);
        var sentBefore = d2.Sent.Count;
        var progress = new Progress(d1);

        var result = await flasher.RunAsync(rig.Engine.Units[0], SimulatedFirmware.Package("2.2.0"), progress.Report, default);

        Assert.Equal("2.2.0", result.NewVersion);
        Assert.Equal(sentBefore, d2.Sent.Count); // not a single command reached the other dongle
        Assert.Equal(LinkStates.Connected, rig.Engine.Units[1].Link.State);
        Assert.Equal("2.1.0", d2.Version);
    }
}
