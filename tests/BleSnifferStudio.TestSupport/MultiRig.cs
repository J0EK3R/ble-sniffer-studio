// Test rig of the multi dongle engine: several simulated dongles, a clock that only moves when told to, a temporary folder.

using System.Text.Json.Nodes;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Model;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// An engine with N simulated dongles <c>d1</c>..<c>dN</c> (ports SIM0..) and a controllable host clock.
/// </summary>
public sealed class MultiRig : IAsyncDisposable
{
    private MultiRig(SimulatedDongleSet set, SnifferEngine engine, TestClock clock, string dir)
    {
        Set = set;
        Engine = engine;
        Clock = clock;
        Dir = dir;
        Air = new SimulatedAir(set.Dongles);
    }

    /// <summary>The simulated dongles.</summary>
    public SimulatedDongleSet Set { get; }

    /// <summary>The engine under test.</summary>
    public SnifferEngine Engine { get; }

    /// <summary>Host clock: the arrival time of every line.</summary>
    public TestClock Clock { get; }

    /// <summary>The radio environment.</summary>
    public SimulatedAir Air { get; }

    /// <summary>Temporary record directory.</summary>
    public string Dir { get; }

    /// <summary>
    /// Creates the rig and waits until every dongle is connected and its on-connect apply is over. <paramref name="initial"/> is the
    /// startup configuration of every dongle (applied by <c>StartupAsync</c>).
    /// </summary>
    public static async Task<MultiRig> CreateAsync(int count, int dedupeMs = 5, int bufferFrames = 20000, JsonObject? initial = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bss-multi-" + Guid.NewGuid().ToString("N"));
        var set = new SimulatedDongleSet(count);
        var specs = Enumerable.Range(0, count).Select(i =>
        {
            var port = SimulatedDongleSet.PortOf(i);
            return new DongleSpec("d" + (i + 1), "Dongle " + (i + 1), set, () => port) { ConfiguredPort = port, Autostart = false, Initial = (JsonObject?)initial?.DeepClone() ?? [] };
        }).ToList();
        var clock = new TestClock();
        var engine = new SnifferEngine(specs, new EngineOptions
        {
            BufferFrames = bufferFrames, RecordDir = dir, DedupeWindowMs = dedupeMs, RetryInitial = TimeSpan.FromMilliseconds(30),
            RetryMax = TimeSpan.FromMilliseconds(100),
        }, clock);
        engine.Open();
        var rig = new MultiRig(set, engine, clock, dir);
        if (!await Polling.UntilAsync(() => engine.Settled, 10000))
        {
            throw new TimeoutException("the engine did not settle");
        }

        return rig;
    }

    /// <summary>
    /// Puts every dongle into BLE mode, running, each on its own advertising channel (the i-th of <paramref name="channels"/>).
    /// </summary>
    public async Task StartBleAsync(params int[] channels)
    {
        for (var i = 0; i < Set.Dongles.Count; i++)
        {
            await Engine.ConfigureAsync(new JsonObject { ["mode"] = "ble", ["adv_channels"] = channels[i % channels.Length].ToString() }, true, "d" + (i + 1));
        }
    }

    /// <summary>
    /// Waits until the engine has taken in (stored or dropped as duplicate) <paramref name="total"/> BLE frames.
    /// </summary>
    public Task<bool> WaitHeardAsync(long total) => Polling.UntilAsync(() =>
    {
        var counters = Engine.Status()["counters"]!;
        return Json.AsLong(counters["ble"]!) + (counters["duplicates"] is { } d ? Json.AsLong(d) : 0) >= total;
    });

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Engine.DisposeAsync();
        if (Directory.Exists(Dir))
        {
            Directory.Delete(Dir, true);
        }
    }
}
