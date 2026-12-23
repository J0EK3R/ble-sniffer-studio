// Tests of the multi dongle engine with simulated dongles (no timing: the host clock is controlled by the test).

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.Model;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class MultiEngineTests
{
    private static readonly string Adv = Lines.AdvIndTest;

    private static List<Frame> Ble(SnifferEngine engine) =>
        [.. engine.GetFrames(0, 5000, null, "asc").Frames.Where(f => f.Kind == FrameKinds.Ble)];

    /// <summary>
    /// Three dongles on channels 37, 38 and 39 hear disjoint traffic; every frame names the dongle that captured it.
    /// </summary>
    [Fact]
    public async Task SplitChannelsGiveDisjointFramesTaggedWithTheirDongle()
    {
        await using var rig = await MultiRig.CreateAsync(3);
        await rig.StartBleAsync(37, 38, 39);
        Assert.Equal(1, rig.Air.EmitBle(1_000, 37, -50, Adv));
        Assert.Equal(1, rig.Air.EmitBle(2_000, 38, -50, Adv));
        Assert.Equal(1, rig.Air.EmitBle(3_000, 39, -50, Adv));
        Assert.True(await rig.WaitHeardAsync(3));
        var frames = Ble(rig.Engine);
        Assert.Equal([("d1", 37), ("d2", 38), ("d3", 39)], frames.OrderBy(f => f.Channel).Select(f => (f.Dongle!, f.Channel!.Value)));
        Assert.Equal(3, (int)Json.AsLong(rig.Engine.Status()["counters"]!["ble"]!)); // counters are the sum over dongles
        Assert.Equal("d2", rig.Engine.Status("d2")["dongle"]!.GetValue<string>());
        Assert.Equal(1, (int)Json.AsLong(rig.Engine.Status("d2")["counters"]!["ble"]!));
    }

    /// <summary>
    /// The same frame heard by two dongles is stored, counted, entered into the device table and offered to subscribers once.
    /// </summary>
    [Fact]
    public async Task TheSameFrameOnTwoDonglesCountsOnce()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 37);
        var offered = new List<Frame>();
        rig.Engine.Subscribe(new Collector(offered));
        Assert.Equal(2, rig.Air.EmitBle(1_000, 37, -50, Adv));
        Assert.True(await rig.WaitHeardAsync(2));
        Assert.Single(Ble(rig.Engine));
        Assert.Equal(1, (int)Json.AsLong(rig.Engine.Status()["counters"]!["duplicates"]!));
        Assert.Equal(1, (int)Json.AsLong(rig.Engine.Status()["counters"]!["ble"]!));
        Assert.Equal(1, (int)Json.AsLong(rig.Engine.ListDevices("all", null, null, "last_seen", 10)["total"]!));
        Assert.Single(offered, f => f.Kind == FrameKinds.Ble);
    }

    /// <summary>
    /// A copy arriving within the window is a duplicate, one arriving later is a second packet, and the same dongle
    /// repeating a frame is never a duplicate.
    /// </summary>
    [Fact]
    public async Task WindowAndSameDongleRules()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 37);
        var (d1, d2) = (rig.Set.Dongles[0], rig.Set.Dongles[1]);
        d1.EmitBle(0, 37, -50, 1, 0, Adv);
        Assert.True(await rig.WaitHeardAsync(1));
        rig.Clock.Advance(4_000); // 4 ms later: inside the 5 ms window
        d2.EmitBle(0, 37, -50, 1, 0, Adv);
        Assert.True(await rig.WaitHeardAsync(2));
        Assert.Single(Ble(rig.Engine));
        rig.Clock.Advance(8_000); // 12 ms after the first copy: a different packet
        d2.EmitBle(0, 37, -50, 1, 0, Adv);
        Assert.True(await rig.WaitHeardAsync(3));
        Assert.Equal(2, Ble(rig.Engine).Count);
        rig.Clock.Advance(1_000);
        d2.EmitBle(0, 37, -50, 1, 0, Adv); // the same dongle again: kept
        Assert.True(await rig.WaitHeardAsync(4));
        Assert.Equal(3, Ble(rig.Engine).Count);
    }

    /// <summary>
    /// With the window set to 0 nothing is dropped.
    /// </summary>
    [Fact]
    public async Task WindowZeroSwitchesTheDedupeOff()
    {
        await using var rig = await MultiRig.CreateAsync(2, dedupeMs: 0);
        await rig.StartBleAsync(37, 37);
        rig.Air.EmitBle(1_000, 37, -50, Adv);
        Assert.True(await rig.WaitHeardAsync(2));
        Assert.Equal(2, Ble(rig.Engine).Count);
    }

    /// <summary>
    /// An unplugged dongle only affects itself: the others keep capturing and the aggregate state says "partial".
    /// </summary>
    [Fact]
    public async Task AnUnpluggedDongleDoesNotDisturbTheOthers()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 38);
        rig.Set.Dongles[1].Unplug();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Units[1].Link.State != LinkStates.Connected));
        Assert.Equal("partial", rig.Engine.LinkState);
        Assert.Equal(LinkStates.Connected, rig.Engine.Units[0].Link.State);
        rig.Air.EmitBle(1_000, 37, -50, Adv);
        Assert.True(await rig.WaitHeardAsync(1));
        rig.Set.Dongles[1].Replug();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.Settled));
        Assert.Equal(LinkStates.Connected, rig.Engine.LinkState);
        Assert.True(rig.Set.Dongles[1].Running); // its configuration was applied again
    }

    /// <summary>
    /// A dongle that never answers makes only its own part of a control call fail; the call reports it per dongle.
    /// </summary>
    [Fact]
    public async Task ASilentDongleFailsAloneAndIsReportedPerDongle()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        rig.Set.Dongles[1].Silent = true;
        var answer = await rig.Engine.ConfigureAsync(new JsonObject { ["mode"] = "ble" }, true);
        Assert.False(answer["applied"]!.GetValue<bool>());
        Assert.True(answer["dongles"]!["d1"]!["applied"]!.GetValue<bool>());
        Assert.NotNull(answer["dongles"]!["d2"]!["error"]);
        Assert.True(rig.Set.Dongles[0].Running);
    }

    /// <summary>
    /// When every dongle fails the call fails; a named unknown dongle lists the valid ids.
    /// </summary>
    [Fact]
    public async Task ErrorsNameTheValidDongles()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var ex = await Assert.ThrowsAsync<ConfigException>(() => rig.Engine.StartAsync("zz"));
        Assert.Contains("valid ids: d1, d2", ex.Message);
        await Assert.ThrowsAsync<ConfigException>(() => rig.Engine.ConfigureAsync(new JsonObject { ["bogus"] = 1 }, null));
    }

    /// <summary>
    /// Following without naming a dongle picks an idle BLE dongle; two followers have two independent connections, each
    /// tagged with its own dongle.
    /// </summary>
    [Fact]
    public async Task TwoDonglesFollowTwoConnections()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 38);
        var first = await rig.Engine.FollowDeviceAsync("AA:BB:CC:DD:EE:01", null);
        var second = await rig.Engine.FollowDeviceAsync("AA:BB:CC:DD:EE:02", null);
        Assert.Equal(("d1", "d2"), (first["dongle"]!.GetValue<string>(), second["dongle"]!.GetValue<string>()));
        var third = await Assert.ThrowsAsync<ConfigException>(() => rig.Engine.FollowDeviceAsync("AA:BB:CC:DD:EE:03", null));
        Assert.Contains("name one", third.Message);
        Assert.Equal("d1", (await rig.Engine.FollowDeviceAsync("AA:BB:CC:DD:EE:01", null))["dongle"]!.GetValue<string>()); // idempotent

        var scenarios = new[] { "50655A21", "50655A22" }
            .Select(aa => ConnectionScenario.Build(new ConnectionScenarioOptions { AccessAddress = aa, Discovery = false, Pairing = false, Losses = false }, 0)).ToList();
        for (var i = 0; i < 2; i++)
        {
            foreach (var line in scenarios[i].Take(12))
            {
                rig.Set.Dongles[i].Emit(line.Line);
            }
        }

        Assert.True(await Polling.UntilAsync(() => rig.Engine.Dissection!.Connections().Select(c => c.Dongle).Distinct().Count() == 2));
        var connections = rig.Engine.Dissection!.Connections();
        Assert.Equal(["d1", "d2"], connections.Select(c => c.Dongle).OrderBy(d => d));
        Assert.Equal(2, connections.Select(c => c.Id).Distinct().Count()); // ids are unique over all dongles
        Assert.True(rig.Engine.Status("d1")["follow"]!["connected"]!.GetValue<bool>());
    }

    /// <summary>
    /// Three reader threads at full speed: the sequence numbers are strictly increasing without gaps or repeats.
    /// </summary>
    [Fact]
    public async Task SequenceNumbersStayGaplessUnderThreeReaders()
    {
        await using var rig = await MultiRig.CreateAsync(3, bufferFrames: 10000);
        await rig.StartBleAsync(37, 38, 39);
        const int perDongle = 1000;
        await Task.WhenAll(Enumerable.Range(0, 3).Select(i => Task.Run(() =>
        {
            for (var n = 0; n < perDongle; n++)
            {
                rig.Set.Dongles[i].EmitBle(n * 1000L, 37 + i, -50, 1, 0, Adv);
            }
        })));
        Assert.True(await rig.WaitHeardAsync(3 * perDongle));
        var seqs = Ble(rig.Engine).Select(f => f.Seq).ToList();
        Assert.Equal(3 * perDongle, seqs.Count);
        Assert.Equal(Enumerable.Range(0, seqs.Count).Select(n => seqs[0] + n), seqs); // no gaps, no repeats
        foreach (var id in new[] { "d1", "d2", "d3" })
        {
            Assert.Equal(perDongle, Ble(rig.Engine).Count(f => f.Dongle == id));
        }
    }

    /// <summary>
    /// The filter key "dongle" narrows frames to one dongle.
    /// </summary>
    [Fact]
    public async Task TheDongleFilterKeyNarrowsFrames()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 38);
        rig.Air.EmitBle(1_000, 37, -50, Adv);
        rig.Air.EmitBle(2_000, 38, -50, Adv);
        Assert.True(await rig.WaitHeardAsync(2));
        var only = rig.Engine.GetFrames(0, 100, new JsonObject { ["kind"] = "ble", ["dongle"] = "d2" }, "asc").Frames;
        Assert.Equal(["d2"], only.Select(f => f.Dongle));
        var both = rig.Engine.GetFrames(0, 100, new JsonObject { ["kind"] = "ble", ["dongle"] = new JsonArray("d1", "d2") }, "asc").Frames;
        Assert.Equal(2, both.Count);
    }

    /// <summary>
    /// The display filter field frame.dongle selects the frames of one dongle.
    /// </summary>
    [Fact]
    public async Task TheDisplayFilterKnowsFrameDongle()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 38);
        rig.Air.EmitBle(1_000, 37, -50, Adv);
        Assert.True(await rig.WaitHeardAsync(1));
        rig.Air.EmitBle(2_000, 38, -50, Adv);
        Assert.True(await rig.WaitHeardAsync(2));
        var source = rig.Engine.Dissection!;
        var filter = source.CompileFilter("frame.dongle == \"d2\"");
        var matching = Ble(rig.Engine).Where(f => filter.Match(source.Dissect(f))).Select(f => f.Dongle);
        Assert.Equal(["d2"], matching);
    }

    /// <summary>
    /// A dongle that comes back under another port name is found again by its serial number.
    /// </summary>
    [Fact]
    public async Task ADongleIsFoundAgainByItsSerialAfterAPortChange()
    {
        var dongle = new SimulatedDongle { Serial = "SER-A" };
        var ports = new MutablePorts([new PortInfo("COM3", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-A")]);
        var claims = new PortClaims();
        var opener = new AnyPortOpener(dongle);
        var spec = new DongleSpec("d1", "", opener, () => PortSelection.SelectFor(ports.List(), new PortSelection.Pin(null, "SER-A"), PortSelection.DefaultUsbIds, "d1", [], claims));
        await using var engine = new SnifferEngine([spec], new EngineOptions { RetryInitial = TimeSpan.FromMilliseconds(30), RetryMax = TimeSpan.FromMilliseconds(100) });
        engine.Open();
        Assert.True(await Polling.UntilAsync(() => engine.Primary.Link.Port == "COM3" && engine.Primary.Link.State == LinkStates.Connected));
        dongle.Unplug();
        Assert.True(await Polling.UntilAsync(() => engine.Primary.Link.State != LinkStates.Connected));
        ports.Set([new PortInfo("COM9", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-A")]);
        dongle.Replug();
        Assert.True(await Polling.UntilAsync(() => engine.Primary.Link.Port == "COM9" && engine.Primary.Link.State == LinkStates.Connected));
    }

    /// <summary>
    /// Two dongles whose ports are swapped by a replug both find their own port again (their old claims must not lock them out).
    /// </summary>
    [Fact]
    public async Task SwappedPortsAreFoundAgainBySerial()
    {
        var a = new SimulatedDongle { Serial = "SER-A" };
        var b = new SimulatedDongle { Serial = "SER-B" };
        var ports = new MutablePorts([new PortInfo("COM5", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-A"), new PortInfo("COM6", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-B")]);
        var claims = new PortClaims();
        var opener = new SerialOpener(ports, a, b);
        DongleSpec Spec(string id, string serial) => new(id, "", opener, () => PortSelection.SelectFor(ports.List(), new PortSelection.Pin(null, serial), PortSelection.DefaultUsbIds, id, [], claims));
        await using var engine = new SnifferEngine([Spec("d1", "SER-A"), Spec("d2", "SER-B")],
            new EngineOptions { RetryInitial = TimeSpan.FromMilliseconds(30), RetryMax = TimeSpan.FromMilliseconds(100), Claims = claims });
        engine.Open();
        Assert.True(await Polling.UntilAsync(() => engine.Units.All(u => u.Link.State == LinkStates.Connected)));
        a.Unplug();
        b.Unplug();
        Assert.True(await Polling.UntilAsync(() => engine.Units.All(u => u.Link.State != LinkStates.Connected)));
        ports.Set([new PortInfo("COM6", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-A"), new PortInfo("COM5", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-B")]);
        a.Replug();
        b.Replug();
        Assert.True(await Polling.UntilAsync(() => engine.Units.All(u => u.Link.State == LinkStates.Connected)));
        Assert.Equal("COM6", engine.Units[0].Link.Port);
        Assert.Equal("COM5", engine.Units[1].Link.Port);
    }

    /// <summary>
    /// A dongle that fails its startup configuration does not stop the others, and the call completes; only when every dongle
    /// fails does it throw. A single dongle keeps throwing.
    /// </summary>
    [Fact]
    public async Task OneFailingDongleDoesNotAbortTheStartup()
    {
        await using var rig = await MultiRig.CreateAsync(2, initial: new JsonObject { ["mode"] = "ble" });
        rig.Set.Dongles[1].Silent = true;
        await rig.Engine.StartupAsync();
        Assert.Equal("ble", rig.Engine.Units[0].Config.Mode);
        rig.Set.Dongles[0].Silent = true;
        await Assert.ThrowsAnyAsync<Exception>(() => rig.Engine.StartupAsync());
    }

    /// <summary>
    /// A marker stays visible when the frames are filtered by dongle.
    /// </summary>
    [Fact]
    public async Task MarkersPassTheDongleFilter()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        rig.Engine.Mark("here");
        var frames = rig.Engine.GetFrames(0, 10, new JsonObject { ["dongle"] = "d2" }, "asc").Frames;
        Assert.Contains(frames, f => f.Kind == FrameKinds.Mark);
    }

    /// <summary>
    /// A single dongle entry whose id is not d1 still works with the dongle filter and by name.
    /// </summary>
    [Fact]
    public async Task ASingleEntryWithAnotherIdIsFilterable()
    {
        var dongle = new SimulatedDongle();
        var spec = new DongleSpec("left", "", dongle, () => "SIM0");
        await using var engine = new SnifferEngine([spec], new EngineOptions());
        engine.Open();
        Assert.True(await Polling.UntilAsync(() => engine.Settled));
        await engine.ConfigureAsync(new JsonObject { ["mode"] = "ble" }, true);
        new SimulatedAir([dongle]).EmitBle(1_000, 37, -50, Adv);
        Assert.True(await Polling.UntilAsync(() => engine.GetFrames(0, 10, new JsonObject { ["dongle"] = "left", ["kind"] = "ble" }, "asc").Frames.Count > 0));
        Assert.Equal("connected", engine.Status("left")["link"]!.GetValue<string>());
    }

    private sealed class Collector(List<Frame> into) : IFrameSubscriber
    {
        public void Offer(Frame frame)
        {
            lock (into)
            {
                into.Add(frame);
            }
        }
    }

    private sealed class MutablePorts(IReadOnlyList<PortInfo> initial) : IPortEnumerator
    {
        private volatile IReadOnlyList<PortInfo> _ports = initial;

        public IReadOnlyList<PortInfo> List() => _ports;

        public void Set(IReadOnlyList<PortInfo> ports) => _ports = ports;
    }

    // Opens the dongle whose serial number the port currently reports (so a swap of port names moves the dongles).
    private sealed class SerialOpener(MutablePorts ports, params SimulatedDongle[] dongles) : ISerialOpener
    {
        public ISerialTransport Open(string port) =>
            dongles.First(d => d.Serial == ports.List().First(p => p.Device == port).Serial).Open(port);
    }

    // Opens the one simulated dongle whatever the port is called (the port name is the thing that changes).
    private sealed class AnyPortOpener(SimulatedDongle dongle) : ISerialOpener
    {
        public ISerialTransport Open(string port) => dongle.Open(port);
    }
}
