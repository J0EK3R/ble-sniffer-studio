// Engine integration of the dissection: simulated connection end to end, reader-path safety and the kill switch.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Model;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Tests that run the dissection through the engine or through the whole simulated scenario.
/// </summary>
public class EngineIntegrationTests
{
    [Fact]
    public void SimulatedConnectionDissectsWithoutErrorsAndNamesEveryHandle()
    {
        var rig = new AnalyzerRig();
        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions(), 1_000_000))
        {
            rig.Feed(line.Line);
        }

        Assert.True(rig.Frames.Count > 60);
        foreach (var frame in rig.Frames.Where(f => f.Kind == FrameKinds.Ble))
        {
            var tree = rig.Service.Dissect(frame); // strict: a violated invariant throws
            Assert.False(tree.Flags.HasFlag(NodeFlags.Error), $"frame {frame.Seq}: {tree.Summary}");
            Assert.NotEmpty(tree.Summary);
        }

        var stats = rig.Service.Stats();
        Assert.Equal(0, stats.DissectorErrors);
        Assert.Equal(0, stats.AnalysisErrors);
        var connection = Assert.Single(rig.Service.Connections());
        Assert.Equal("terminate", connection.Reason);
        Assert.True(connection.Retransmissions >= 1);
        Assert.True(connection.MissedEvents >= 3);
        var map = rig.Service.GattMap(connection.Peer, 300)!;
        Assert.Equal(ConnectionScenario.DeviceName, map.DeviceName);
        Assert.Contains(map.Entries, e => e.Handle == 0x0C && e.Name is not null);
    }

    [Fact]
    public void CachedReconnectScenarioUsesCachedQuality()
    {
        var rig = new AnalyzerRig();
        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions(), 1_000_000))
        {
            rig.Feed(line.Line);
        }

        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions { AccessAddress = "50655A22", Discovery = false, Pairing = false, Losses = false }, 90_000_000))
        {
            rig.Feed(line.Line);
        }

        var cached = rig.Frames.Where(f => f.Link?.Att?.Attribute?.Quality == AttrQuality.Cached);
        Assert.NotEmpty(cached);
    }

    [Fact]
    public async Task ReaderThreadWaitingForTheAnalyzerDoesNotBlockStatusOrFrames()
    {
        await using var rig = await EngineRig.CreateAsync();
        var service = Assert.IsType<DissectionService>(rig.Engine.Dissection);
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        // The lock is held by a helper thread (a lock must be released by the thread that took it).
        var holder = Task.Run(() =>
        {
            lock (service.Analyzer.Gate)
            {
                held.Set();
                release.Wait();
            }
        });
        held.Wait();
        rig.Dongle.EmitBle(1_000_000, 37, -58, 1, 0, Lines.AdvIndTest); // the reader now waits for the analyzer lock
        var status = Task.Run(() =>
        {
            rig.Engine.Status();
            rig.Engine.GetFrames(0, 10, null, "asc");
        });
        // generous limit: only a real deadlock can exceed it
        var finished = await Task.WhenAny(status, Task.Delay(TimeSpan.FromSeconds(60)));
        release.Set();
        await holder;
        Assert.Same(status, finished);
        await status;
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 1));
    }

    [Fact]
    public async Task DisabledDissectionLeavesNoTraceInTheEngine()
    {
        var dongle = new SimulatedDongle("2.1.0");
        await using var engine = new SnifferEngine(dongle, () => "SIM0", new EngineOptions { Dissect = false, RecordDir = Path.GetTempPath() });
        Assert.Null(engine.Dissection);
        engine.Open();
        Assert.True(await Polling.UntilAsync(() => engine.Settled));
        dongle.EmitBle(1_000_000, 37, -58, 1, 0, Lines.AdvIndTest);
        Assert.True(await Polling.UntilAsync(() => engine.LastSeq >= 1));
        Assert.Null(engine.GetFrames(0, 10, null, "asc").Frames[0].Link);
    }
}
