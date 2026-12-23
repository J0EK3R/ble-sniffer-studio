// Engine tests against the simulated dongle (ported from the Python test suite): configure / start / stop / follow,
// wait_for, counters, reconnect, recording, buffer export.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.Model;
using BleSnifferStudio.Recording;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Behaviour of <see cref="SnifferEngine"/>.
/// </summary>
public class EngineTests
{
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static string[] After(EngineRig rig, int index) => rig.Dongle.Sent.Skip(index).ToArray();

    /// <summary>
    /// Configuring BLE mode sends the exact firmware command sequence.
    /// </summary>
    [Fact]
    public async Task ConfigureBleSendsExactSequence()
    {
        await using var rig = await EngineRig.CreateAsync();
        var n = rig.Dongle.Sent.Count;
        var result = await rig.Engine.ConfigureAsync(Obj("""{"dwell_ms":100,"adv_channels":"37,39"}"""), true);
        Assert.Equal(["stop", "mode ble", "bch 37,39", "bdwell 100", "brssi -127", "badv off", "brsp on", "bfollow off", "start"], After(rig, n));
        Assert.True(result["applied"]!.GetValue<bool>());
        Assert.True(result["running"]!.GetValue<bool>());
        Assert.Equal(100, result["config"]!["dwell_ms"]!.Num());
        Assert.True(rig.Dongle.Running);
        Assert.Equal("ble", rig.Dongle.Mode);
    }

    /// <summary>
    /// Configuring XN297L address mode sends the sync word derived from the address.
    /// </summary>
    [Fact]
    public async Task ConfigureXnSequence()
    {
        await using var rig = await EngineRig.CreateAsync();
        var n = rig.Dongle.Sent.Count;
        await rig.Engine.ConfigureAsync(Obj("""{"mode":"xn297l","sync_mode":"address","address":"C1C2C3C4C5","channels":"2"}"""), true);
        Assert.Equal(["stop", "mode xn297l", "sync 2675882844", "len 34", "ch 2", "dwell 300", "rate nrf1m", "start"], After(rig, n));
    }

    /// <summary>
    /// An invalid configuration sends nothing and changes nothing.
    /// </summary>
    [Fact]
    public async Task InvalidConfigSendsNothing()
    {
        await using var rig = await EngineRig.CreateAsync();
        var n = rig.Dongle.Sent.Count;
        await Assert.ThrowsAsync<ConfigException>(() => rig.Engine.ConfigureAsync(Obj("""{"adv_channels":"40"}"""), null));
        Assert.Equal(n, rig.Dongle.Sent.Count);
        Assert.Equal("37,38,39", rig.Engine.Config.AdvChannels);
    }

    /// <summary>
    /// The running state is kept across configure calls unless start is given.
    /// </summary>
    [Fact]
    public async Task ConfigureKeepsRunningState()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        Assert.True(rig.Dongle.Running);
        await rig.Engine.ConfigureAsync(Obj("""{"dwell_ms":10}"""), null);
        Assert.True(rig.Dongle.Running);
        await rig.Engine.StopAsync();
        await rig.Engine.ConfigureAsync(Obj("""{"dwell_ms":20}"""), null);
        Assert.False(rig.Dongle.Running);
    }

    /// <summary>
    /// Start and stop do not re-send the configuration.
    /// </summary>
    [Fact]
    public async Task StartStopWithoutReapplying()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        var n = rig.Dongle.Sent.Count;
        await rig.Engine.StopAsync();
        await rig.Engine.StartAsync();
        Assert.Equal(["stop", "start"], After(rig, n));
    }

    /// <summary>
    /// Firmware that rejects "mode ble" gives the documented message.
    /// </summary>
    [Fact]
    public async Task OldFirmwareGivesClearError()
    {
        await using var rig = await EngineRig.CreateAsync(version: "2.0.0");
        var ex = await Assert.ThrowsAsync<ConfigException>(() => rig.Engine.ConfigureAsync([], true));
        Assert.Equal(SnifferConfig.FirmwareTooOld, ex.Message);
        var status = rig.Engine.Status();
        Assert.False(status["fw_ok"]!.GetValue<bool>());
        Assert.Equal(SnifferConfig.FirmwareTooOld, status["last_error"]!.GetValue<string>());
    }

    /// <summary>
    /// A dongle that rejects bfollow later gives the follow message.
    /// </summary>
    [Fact]
    public async Task FollowRejectedByFirmware()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Dongle.Version = "2.0.0";
        var ex = await Assert.ThrowsAsync<ConfigException>(() => rig.Engine.FollowDeviceAsync("AA:BB:CC:DD:EE:FF", null));
        Assert.Equal(SnifferConfig.FirmwareNoFollow, ex.Message);
    }

    /// <summary>
    /// Following a device sends only bfollow.
    /// </summary>
    [Fact]
    public async Task FollowSendsOnlyBfollow()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        var n = rig.Dongle.Sent.Count;
        var result = await rig.Engine.FollowDeviceAsync("11:22:33:44:55:66", 1);
        Assert.Equal(["bfollow 112233445566,1"], After(rig, n));
        Assert.Equal("112233445566,1", result["follow"]!.GetValue<string>());
        await rig.Engine.FollowDeviceAsync("off", null);
        Assert.Equal("bfollow off", rig.Dongle.Sent[^1]);
    }

    /// <summary>
    /// Following in XN297L mode is an error.
    /// </summary>
    [Fact]
    public async Task FollowInXnModeIsAnError()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.ConfigureAsync(Obj("""{"mode":"xn297l"}"""), null);
        var ex = await Assert.ThrowsAsync<ConfigException>(() => rig.Engine.FollowDeviceAsync("AA:BB:CC:DD:EE:FF", null));
        Assert.Contains("only valid in mode ble", ex.Message);
    }

    /// <summary>
    /// While the dongle is absent changes are pending and applied on connect.
    /// </summary>
    [Fact]
    public async Task PendingWhileDisconnectedAndAppliedOnConnect()
    {
        var rig = await EngineRig.CreateAsync(waitConnected: false);
        await using var _ = rig;
        rig.Dongle.Unplug();
        await Polling.UntilAsync(() => rig.Engine.LinkState != LinkStates.Connected);
        var result = await rig.Engine.ConfigureAsync(Obj("""{"dwell_ms":55}"""), true);
        Assert.False(result["applied"]!.GetValue<bool>());
        Assert.True(result["pending"]!.GetValue<bool>());
        Assert.True((await rig.Engine.StartAsync())["pending"]!.GetValue<bool>());
        rig.Dongle.Replug();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Running));
        Assert.Contains("bdwell 55", rig.Dongle.Sent);
        Assert.True(rig.Dongle.Running);
    }

    /// <summary>
    /// Frames flow into buffer, devices and counters; unknown lines are counted and kept for diagnosis.
    /// </summary>
    [Fact]
    public async Task FramesFlowIntoBufferDevicesAndCounters()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Dongle.EmitBle(1_000_000, 37, -58, 1, 0, Lines.AdvIndTest);
        rig.Dongle.EmitBle(1_000_500, 38, -80, 0, 0, Lines.AdvIndNoName);
        rig.Dongle.Emit("I drop n=3");
        rig.Dongle.Emit("garbage line");
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Status()["counters"]!["unknown_lines"]!.Num() == 1));
        var status = rig.Engine.Status();
        var counters = status["counters"]!;
        Assert.Equal(2, counters["frames"]!.Num());
        Assert.Equal(1, counters["crc_bad"]!.Num());
        Assert.Equal(3, counters["dongle_dropped"]!.Num());
        Assert.Equal("garbage line", status["diag"]![0]!.GetValue<string>());
        Assert.Equal(3, status["buffer"]!["last_seq"]!.Num());
        Assert.Equal(2, counters["rx_rate_per_s"]!.Num());
        var devices = rig.Engine.ListDevices("all", null, null, "last_seen", 30);
        Assert.Equal(1, devices["total"]!.Num());
        Assert.Equal("Test", devices["devices"]![0]!["name"]!.GetValue<string>());
    }

    /// <summary>
    /// get_frames pages with since / limit / filter / order.
    /// </summary>
    [Fact]
    public async Task GetFramesSinceLimitAndFilter()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        for (var i = 0; i < 5; i++)
        {
            rig.Dongle.EmitBle(1000 + i, 37, -50 - i, 1, 0, Lines.AdvIndTest);
        }

        Assert.True(await rig.WaitSeqAsync(5));
        var first = rig.Engine.GetFrames(0, 2, null, "asc");
        Assert.Equal([1L, 2L], first.Frames.Select(f => f.Seq));
        Assert.Equal(2, first.NextSeq);
        Assert.False(first.Gap);
        var rest = rig.Engine.GetFrames(first.NextSeq, 10, null, "asc");
        Assert.Equal([3L, 4L, 5L], rest.Frames.Select(f => f.Seq));
        Assert.Equal(5, rest.NextSeq);
        Assert.Equal([1L, 2L, 3L], rig.Engine.GetFrames(0, 50, Obj("""{"rssi_min":-52}"""), "asc").Frames.Select(f => f.Seq));
        Assert.Equal([5L, 4L], rig.Engine.GetFrames(0, 2, null, "desc").Frames.Select(f => f.Seq));
    }

    /// <summary>
    /// wait_for finds present frames, waits for later ones and times out cleanly.
    /// </summary>
    [Fact]
    public async Task WaitForPresentLaterAndTimeout()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Dongle.EmitBle(1000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(1));
        var present = await rig.Engine.WaitForAsync(Obj("""{"name":"Test"}"""), 0, 1, 1);
        Assert.True(present.Matched);
        Assert.Equal(1, present.NextSeq);
        var seq = rig.Engine.LastSeq;
        var later = rig.Engine.WaitForAsync(Obj("""{"channel":38}"""), seq, 5, 1);
        rig.Dongle.EmitBle(2000, 38, -50, 1, 0, Lines.AdvIndTest);
        var laterResult = await later;
        Assert.True(laterResult.Matched);
        Assert.Equal(38, laterResult.Frames[0].Channel);
        var missed = await rig.Engine.WaitForAsync(Obj("""{"channel":39}"""), seq, 0.3, 1);
        Assert.False(missed.Matched);
        Assert.True(missed.TimedOut);
        Assert.True(missed.WaitedMs >= 250);
    }

    /// <summary>
    /// Frames that arrive between the stimulus and the call are found when since is given (race free).
    /// </summary>
    [Fact]
    public async Task WaitForIsRaceFreeWithSince()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        var seq = rig.Engine.LastSeq;
        rig.Dongle.EmitBle(1000, 37, -50, 1, 0, Lines.AdvIndTest); // the "response" arrives before wait_for is called
        Assert.True(await rig.WaitSeqAsync(seq + 1));
        var result = await rig.Engine.WaitForAsync(Obj("""{"name":"Test"}"""), seq, 1, 1);
        Assert.True(result.Matched);
    }

    /// <summary>
    /// Without since only frames after the call count; count needs several matches.
    /// </summary>
    [Fact]
    public async Task WaitForCountAndDefaultSince()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Dongle.EmitBle(1, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(1));
        Assert.False((await rig.Engine.WaitForAsync(null, null, 0.2, 1)).Matched);
        var wait = rig.Engine.WaitForAsync(Obj("""{"name":"Test"}"""), null, 5, 3);
        for (var i = 0; i < 3; i++)
        {
            rig.Dongle.EmitBle(10 + i, 37, -50, 1, 0, Lines.AdvIndTest);
        }

        var result = await wait;
        Assert.True(result.Matched);
        Assert.Equal(3, result.Frames.Count);
    }

    /// <summary>
    /// Filters see marks and connection events (label, kind, where).
    /// </summary>
    [Fact]
    public async Task WaitForMatchesMarksAndConnectionEvents()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        await rig.Engine.FollowDeviceAsync("11:22:33:44:55:66", 1);
        var seq = rig.Engine.LastSeq;
        var mark = rig.Engine.Mark("before-cmd");
        rig.Dongle.Emit("I conn new aa=50655A21 int=24 t=5");
        rig.Dongle.EmitBle(7, 12, -60, 0x05, 3, Lines.DataHex("50655A21", 0x03, [0x02, 0x13]));
        Assert.Equal(mark.Seq, (await rig.Engine.WaitForAsync(Obj("""{"label":"before"}"""), seq - 1, 1, 1)).Frames[0].Seq);
        Assert.True((await rig.Engine.WaitForAsync(Obj("""{"kind":"conn"}"""), seq, 2, 1)).Matched);
        Assert.True((await rig.Engine.WaitForAsync(Obj("""{"kind":"conn","where":{"ev":"new","aa":"50655A21"}}"""), seq, 2, 1)).Matched);
        Assert.True((await rig.Engine.WaitForAsync(Obj("""{"where":{"ll":"LL control LL_TERMINATE_IND"}}"""), seq, 2, 1)).Matched);
        var follow = rig.Engine.Status()["follow"]!;
        Assert.True(follow["connected"]!.GetValue<bool>());
        Assert.Equal("50655A21", follow["aa"]!.GetValue<string>());
    }

    /// <summary>
    /// A wait ends early with the link state when the dongle goes away.
    /// </summary>
    [Fact]
    public async Task WaitForReturnsWhenLinkIsDown()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        var wait = rig.Engine.WaitForAsync(Obj("""{"name":"x"}"""), null, 30, 1);
        rig.Dongle.Unplug();
        var result = await wait.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(result.Matched);
        Assert.False(result.TimedOut);
        Assert.Equal("disconnected", result.Link);
    }

    /// <summary>
    /// Cancelling the request ends the wait.
    /// </summary>
    [Fact]
    public async Task WaitForCanBeCancelled()
    {
        await using var rig = await EngineRig.CreateAsync();
        using var cts = new CancellationTokenSource();
        var wait = rig.Engine.WaitForAsync(Obj("""{"name":"x"}"""), null, 30, 1, cts.Token);
        cts.CancelAfter(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }

    /// <summary>
    /// Clearing keeps the numbering.
    /// </summary>
    [Fact]
    public async Task ClearBufferKeepsNumbering()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Dongle.EmitBle(1, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(1));
        var cleared = rig.Engine.ClearBuffer(true);
        Assert.Equal(1, cleared["cleared"]!.Num());
        Assert.Equal(1, cleared["last_seq"]!.Num());
        Assert.Equal(0, rig.Engine.ListDevices("all", null, null, "last_seen", 30)["total"]!.Num());
        Assert.Equal(2, rig.Engine.Mark("x").Seq);
    }

    /// <summary>
    /// After an unplug / replug the configuration is re-applied and capturing restarts.
    /// </summary>
    [Fact]
    public async Task ReconnectReappliesConfigurationAndRestarts()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.ConfigureAsync(Obj("""{"dwell_ms":123}"""), true);
        rig.Dongle.Unplug();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LinkState == LinkStates.Disconnected));
        Assert.False(rig.Engine.Status()["running"]!.GetValue<bool>());
        rig.Dongle.Replug();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Running));
        Assert.Equal("ble", rig.Dongle.Mode);
        Assert.True(rig.Dongle.Running);
        Assert.Contains("bdwell 123", rig.Dongle.Sent.TakeLast(8));
        Assert.Equal(1, rig.Engine.Status()["counters"]!["reconnects"]!.Num());
        rig.Dongle.EmitBle(5, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(1));
    }

    /// <summary>
    /// The decoder context follows the configuration (XN297L).
    /// </summary>
    [Fact]
    public async Task DecoderContextFollowsConfiguration()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.ConfigureAsync(Obj("""{"mode":"xn297l","sync_mode":"promiscuous","address_length":5}"""), true);
        rig.Dongle.EmitXn(100, 2, -50, Convert.FromHexString("C1C2C3C4C5"), [0xAD, 1, 2]);
        Assert.True(await rig.WaitSeqAsync(1));
        var frame = rig.Engine.GetFrames(0, 50, null, "asc").Frames[0];
        Assert.Equal("xn", frame.Kind);
        Assert.Equal("C1C2C3C4C5", frame.Decoded.Str("addr"));
        Assert.True(frame.Gen >= 1);
    }

    private sealed class CollectingSubscriber : IFrameSubscriber
    {
        public List<long> Seqs { get; } = [];

        public void Offer(Frame frame) => Seqs.Add(frame.Seq);
    }

    /// <summary>
    /// Subscribers receive every ingested frame.
    /// </summary>
    [Fact]
    public async Task SubscribersGetFrames()
    {
        await using var rig = await EngineRig.CreateAsync();
        var sub = new CollectingSubscriber();
        rig.Engine.Subscribe(sub);
        rig.Engine.Mark("m");
        Assert.Equal([1L], sub.Seqs);
    }

    /// <summary>
    /// Disconnect releases the port, configuration stays pending, connect takes it again and applies.
    /// </summary>
    [Fact]
    public async Task DisconnectAndConnect()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.DisconnectAsync();
        Assert.Equal("released", rig.Engine.Status()["link"]!.GetValue<string>());
        Assert.False((await rig.Engine.ConfigureAsync(Obj("""{"dwell_ms":9}"""), null))["applied"]!.GetValue<bool>());
        rig.Engine.Connect();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LinkState == LinkStates.Connected));
        Assert.True(await Polling.UntilAsync(() => rig.Dongle.Sent.Contains("bdwell 9")));
    }

    /// <summary>
    /// A recording through the engine stops automatically when the mode changes.
    /// </summary>
    [Fact]
    public async Task RecordingStopsOnModeChange()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Engine.RecordStart("bench", "pcapng");
        rig.Dongle.EmitBle(1000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(1));
        Assert.Equal(1, rig.Engine.Status()["recording"]!["frames"]!.Num());
        var result = await rig.Engine.ConfigureAsync(Obj("""{"mode":"xn297l"}"""), null);
        Assert.Equal(1, result["recording_stopped"]!["frames"]!.Num());
        Assert.Null(rig.Engine.Status()["recording"]);
        Assert.Equal(result["recording_stopped"]!["file"]!.GetValue<string>(), rig.Engine.ListRecordings(20)[0]!["file"]!.GetValue<string>());
    }

    /// <summary>
    /// save_pcap exports the ring buffer with filter, markers and until.
    /// </summary>
    [Fact]
    public async Task SavePcapExportsRingBuffer()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Dongle.EmitBle(1000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(1));
        rig.Engine.Mark("hello");
        rig.Dongle.EmitBle(2000, 38, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(3));
        var result = rig.Engine.SavePcap("back", 0, null, Obj("""{"channel":38}"""), 20000, "pcapng");
        Assert.Equal(1, result["frames"]!.Num());
        Assert.Equal("hello", result["marks"]![0]!["label"]!.GetValue<string>());
        Assert.Equal(1, rig.Engine.SavePcap("upto", 0, 1, null, 20000, "pcapng")["frames"]!.Num());
        Assert.Throws<RecordingException>(() => rig.Engine.SavePcap("none", 0, null, Obj("""{"channel":5}"""), 10, "pcapng"));
    }

    /// <summary>
    /// A client that asks from since=0 after a clear sees no gap.
    /// </summary>
    [Fact]
    public async Task GetFramesAfterClearIsNoGap()
    {
        await using var rig = await EngineRig.CreateAsync();
        for (var i = 0; i < 3; i++)
        {
            rig.Engine.Mark($"m{i}");
        }

        rig.Engine.ClearBuffer(true);
        Assert.False(rig.Engine.GetFrames(0, 50, null, "asc").Gap);
        rig.Engine.Mark("after");
        var answer = rig.Engine.GetFrames(0, 50, null, "asc");
        Assert.False(answer.Gap);
        Assert.Equal(["after"], answer.Frames.Select(f => f.Label));
    }

    /// <summary>
    /// The followed-connection state resets when following is switched off or the mode changes.
    /// </summary>
    [Fact]
    public async Task FollowConnectedResets()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        await rig.Engine.FollowDeviceAsync("11:22:33:44:55:66", 1);
        rig.Dongle.Emit("I conn new aa=50655A21 int=24 t=5");
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Status()["follow"]!["connected"]!.GetValue<bool>()));
        await rig.Engine.FollowDeviceAsync("off", null);
        Assert.Null(rig.Engine.Status()["follow"]!["addr"]);
        await rig.Engine.FollowDeviceAsync("11:22:33:44:55:66", 1); // the old event must not revive the state
        Assert.False(rig.Engine.Status()["follow"]!["connected"]!.GetValue<bool>());
        rig.Dongle.Emit("I conn new aa=50655A21 int=24 t=6");
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Status()["follow"]!["connected"]!.GetValue<bool>()));
        await rig.Engine.ConfigureAsync(Obj("""{"mode":"xn297l"}"""), null);
        Assert.False(rig.Engine.Status()["follow"]!["connected"]!.GetValue<bool>());
    }

    /// <summary>
    /// The ring buffer overwrites old frames and reports a gap to a slow reader.
    /// </summary>
    [Fact]
    public async Task OverwrittenFramesReportGap()
    {
        await using var rig = await EngineRig.CreateAsync(bufferFrames: 100);
        for (var i = 0; i < 150; i++)
        {
            rig.Engine.Mark("m");
        }

        var answer = rig.Engine.GetFrames(0, 500, null, "asc");
        Assert.True(answer.Gap);
        Assert.Equal(51, answer.OldestSeq);
        Assert.Equal(100, answer.Frames.Count);
    }

    /// <summary>
    /// A flood of frames is ingested without loss and with contiguous sequence numbers.
    /// </summary>
    [Fact]
    public async Task FloodKeepsSequenceContiguous()
    {
        await using var rig = await EngineRig.CreateAsync(bufferFrames: 1_000_000);
        await rig.Engine.StartAsync();
        const int total = 20_000;
        for (var i = 0; i < total; i++)
        {
            rig.Dongle.EmitBle(1000 + i, 37, -50, 1, 0, Lines.AdvIndTest);
        }

        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= total, 20000));
        var frames = rig.Engine.GetFrames(0, 500, null, "desc");
        Assert.Equal(total, frames.LastSeq);
        Assert.Equal(total, rig.Engine.Status()["counters"]!["frames"]!.Num());
    }

    /// <summary>
    /// A recording that fails (disk full, file removed) ends with a visible error; capture and the serial link go on.
    /// </summary>
    [Fact]
    public async Task FailingRecordingEndsWithAnErrorAndCaptureContinues()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Engine.Recorder.WriterFactory = (_, _, _, _) => new ThrowingWriter();
        rig.Engine.RecordStart("broken", "pcapng");
        rig.Dongle.EmitBle(1000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(1));
        var status = rig.Engine.Status();
        Assert.Null(status["recording"]);
        Assert.Contains("disk full", status["recording_error"]!.GetValue<string>());
        Assert.Contains("disk full", status["last_error"]!.GetValue<string>());

        // the reader thread survived: more frames arrive and the link was never re-opened
        rig.Dongle.EmitBle(2000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(2));
        Assert.Equal(0, rig.Engine.Link.Reconnects);
        Assert.Equal(LinkStates.Connected, rig.Engine.LinkState);

        // a new recording starts cleanly and clears the old error
        rig.Engine.Recorder.WriterFactory = RecordingFiles.CreateWriter;
        rig.Engine.RecordStart("good", "pcapng");
        Assert.Null(rig.Engine.Status()["recording_error"]);
        rig.Dongle.EmitBle(3000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(3));
        Assert.Equal(1, rig.Engine.Status()["recording"]!["frames"]!.Num());
    }

    /// <summary>
    /// When the recording cannot be closed at shutdown (disk full), the dongle still gets "stop" and the port is closed.
    /// </summary>
    [Fact]
    public async Task ShutdownStopsTheDongleEvenIfTheRecordingCannotBeClosed()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        rig.Engine.Recorder.StreamWrapper = file => new FailingCloseStream(file);
        rig.Engine.Recorder.WriterFactory = (_, _, _, _) => new ThrowingWriter();
        rig.Engine.RecordStart("doomed", "pcapng");
        Assert.True(rig.Engine.Recorder.IsActive);
        var stopsBefore = rig.Dongle.Sent.Count(c => c == "stop");

        await rig.Engine.DisposeAsync(); // must not throw

        Assert.True(rig.Dongle.Sent.Count(c => c == "stop") > stopsBefore, "the dongle was not stopped");
        Assert.NotEqual(LinkStates.Connected, rig.Engine.LinkState);
    }

    /// <summary>
    /// A subscriber that throws neither stops the capture nor starves the other subscribers.
    /// </summary>
    [Fact]
    public async Task FailingSubscriberDoesNotBreakTheLink()
    {
        await using var rig = await EngineRig.CreateAsync();
        await rig.Engine.StartAsync();
        var healthy = new CountingSubscriber();
        rig.Engine.Subscribe(new ThrowingSubscriber());
        rig.Engine.Subscribe(healthy);
        for (var i = 0; i < 3; i++)
        {
            rig.Dongle.EmitBle(1000 + i, 37, -50, 1, 0, Lines.AdvIndTest);
        }

        Assert.True(await rig.WaitSeqAsync(3));
        Assert.Equal(3, healthy.Count);
        Assert.Equal(0, rig.Engine.Link.Reconnects);
    }

    /// <summary>
    /// The live view examines at most the newest scan window, so its cost does not grow with the buffer size.
    /// </summary>
    [Fact]
    public async Task NewestFramesExamineABoundedWindow()
    {
        const int total = SnifferEngine.NewestScanWindow + 5_000;
        await using var rig = await EngineRig.CreateAsync(bufferFrames: 50_000);
        await rig.Engine.StartAsync();
        for (var i = 0; i < total; i++)
        {
            rig.Dongle.EmitBle(1000 + i, 37, -50, 1, 0, Lines.AdvIndTest);
        }

        Assert.True(await rig.WaitSeqAsync(total));
        var all = rig.Engine.GetNewestFrames(200, new JsonObject());
        Assert.Equal(SnifferEngine.NewestScanWindow, all.Scanned);
        Assert.Equal(200, all.Frames.Count);
        Assert.Equal(total, all.Frames[0].Seq); // newest first
        Assert.Equal(total - 199, all.Frames[^1].Seq);

        var none = rig.Engine.GetNewestFrames(200, Obj("""{"name":"does-not-exist"}"""));
        Assert.Empty(none.Frames);
        Assert.Equal(SnifferEngine.NewestScanWindow, none.Scanned); // a rare filter still looks at the window only
    }

    // File stream that fails when it is closed (the last buffer cannot be written).
    private sealed class FailingCloseStream(FileStream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            inner.Dispose();
            if (disposing)
            {
                throw new IOException("disk full");
            }
        }
    }

    // Packet writer whose disk is full.
    private sealed class ThrowingWriter : IPacketWriter
    {
        public void WritePacket(long tsUs, byte[] payload, string? comment) => throw new IOException("disk full");
    }

    // Subscriber that always fails.
    private sealed class ThrowingSubscriber : IFrameSubscriber
    {
        public void Offer(Frame frame) => throw new InvalidOperationException("subscriber broken");
    }

    // Subscriber that counts the frames it gets.
    private sealed class CountingSubscriber : IFrameSubscriber
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Offer(Frame frame) => Interlocked.Increment(ref _count);
    }
}
