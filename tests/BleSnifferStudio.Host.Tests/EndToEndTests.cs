// End-to-end tests: real Kestrel listener on a free port, MCP over HTTP, simulated dongle.

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class EndToEndTests
{
    [Fact]
    public async Task InitializeListAndStatusWorkOverHttp()
    {
        await using var rig = await HostRig.StartAsync();
        var init = await rig.RpcAsync("initialize", new JsonObject { ["protocolVersion"] = "2025-06-18" });
        Assert.Equal("ble-sniffer-studio", init["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        var list = await rig.RpcAsync("tools/list");
        Assert.Equal(19, list["result"]!["tools"]!.AsArray().Count); // the original 16 plus the three dissection tools
        var (status, isError) = await rig.CallAsync("status");
        Assert.False(isError);
        Assert.Equal("connected", status["link"]!.GetValue<string>());
    }

    [Fact]
    public async Task DissectionSwitchedOffRestoresTheSixteenTools()
    {
        await using var rig = await HostRig.StartAsync(tweak: s => s.Dissect = new Config.DissectSettings { Enabled = false });
        var list = await rig.RpcAsync("tools/list");
        Assert.Equal(16, list["result"]!["tools"]!.AsArray().Count);
        var (status, _) = await rig.CallAsync("status");
        Assert.Null(status["dissect"]);
    }

    [Fact]
    public async Task StartMarkWaitForGetFramesSequence()
    {
        await using var rig = await HostRig.StartAsync();
        await rig.CallAsync("configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        var (mark, _) = await rig.CallAsync("mark", new JsonObject { ["label"] = "stimulus" });
        var wait = rig.CallAsync("wait_for", new JsonObject
        {
            ["filter"] = new JsonObject { ["kind"] = "ble" }, ["since"] = mark["seq"]!.Num(), ["timeout_s"] = 20,
        });
        rig.Dongle.EmitBle(5000, 37, -40, 1, 0, Lines.AdvIndTest);
        var (answer, isError) = await wait;
        Assert.False(isError);
        Assert.True(answer["matched"]!.GetValue<bool>());
        var (frames, _) = await rig.CallAsync("get_frames", new JsonObject { ["since"] = mark["seq"]!.Num() });
        Assert.Equal(1, frames["count"]!.Num());
        Assert.Equal("Test", frames["frames"]![0]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task RecordingAndDevicesWorkEndToEnd()
    {
        await using var rig = await HostRig.StartAsync();
        await rig.CallAsync("configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        var (started, startError) = await rig.CallAsync("record_start", new JsonObject { ["name"] = "e2e" });
        Assert.False(startError, started.ToJsonString());
        rig.Dongle.EmitBle(5000, 37, -40, 1, 0, Lines.AdvIndTest);
        rig.Dongle.EmitBle(6000, 38, -42, 1, 0, Lines.AdvIndNoName);
        Assert.True(await Polling.UntilAsync(() => rig.App.Engine.LastSeq >= 2));
        var (stopped, _) = await rig.CallAsync("record_stop");
        Assert.Equal(2, stopped["frames"]!.Num());
        Assert.True(File.Exists(stopped["path"]!.GetValue<string>()));
        var (devices, _) = await rig.CallAsync("list_devices", new JsonObject { ["kind"] = "ble" });
        Assert.Equal(2, devices["devices"]!.AsArray().Count);
    }

    [Fact]
    public async Task UnplugAndReplugReconnectsAndReappliesConfig()
    {
        await using var rig = await HostRig.StartAsync();
        await rig.CallAsync("configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        rig.Dongle.Unplug();
        Assert.True(await Polling.UntilAsync(() => rig.App.Engine.LinkState != "connected"));
        rig.Dongle.Replug();
        Assert.True(await Polling.UntilAsync(() => rig.App.Engine.LinkState == "connected"));
        Assert.True(await Polling.UntilAsync(() => rig.App.Engine.Settled && rig.Dongle.Mode == "ble" && rig.Dongle.Running));
    }

    [Fact]
    public async Task ToolCalledEventReachesSubscribers()
    {
        await using var rig = await HostRig.StartAsync();
        var seen = new List<string>();
        rig.App.ToolCalled += r => { lock (seen) { seen.Add(r.Tool); } };
        await rig.CallAsync("status");
        lock (seen)
        {
            Assert.Equal(["status"], seen);
        }
    }
}
