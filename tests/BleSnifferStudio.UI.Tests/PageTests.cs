// Component tests of the pages against a real engine with the simulated dongle.

using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using BleSnifferStudio.UI.Pages;
using BleSnifferStudio.Model;
using Microsoft.Extensions.DependencyInjection;
using Bunit;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

public sealed class PageTests : BunitContext
{
    private sealed class FakeSaver : IStartupConfigSaver
    {
        public System.Text.Json.Nodes.JsonObject? Saved { get; private set; }

        public string Save(System.Text.Json.Nodes.JsonObject initial)
        {
            Saved = initial;
            return "saved";
        }
    }

    private static StudioContext ContextFor(EngineRig rig, FakeSaver? saver = null) => new(rig.Engine, new ActivityLog(),
        new StudioInfoView("http://127.0.0.1:8780/mcp", true, "Listening", rig.Dir, null), null, saver);

    private async Task<EngineRig> RigWithBleFramesAsync(int count = 5)
    {
        var rig = await EngineRig.CreateAsync();
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        for (var i = 0; i < count; i++)
        {
            rig.Dongle.EmitBle(1000 + i * 1000, 37, -50, 1, 0, i % 2 == 0 ? Lines.AdvIndTest : Lines.AdvIndNoName);
        }

        Assert.True(await rig.WaitSeqAsync(count));
        Services.AddSingleton(ContextFor(rig));
        return rig;
    }

    [Fact]
    public async Task LiveShowsTheNewestFramesFirst()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<Live>();
        var rows = cut.FindAll("table.grid tbody tr");
        Assert.Equal(5, rows.Count);
        Assert.Contains("5", rows[0].QuerySelector("td")!.TextContent);
        Assert.Contains("ADV_IND", cut.Markup);
    }

    [Fact]
    public async Task LiveFilterNarrowsTheRowsAndShowsMcpErrorTexts()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<Live>();
        cut.FindAll("input").First(i => i.Parent!.TextContent.StartsWith("name")).Change("Test");
        cut.FindAll("button").First(b => b.TextContent == "Apply").Click();
        Assert.Equal(3, cut.FindAll("table.grid tbody tr").Count); // frames 1, 3 and 5 carry the name
        cut.Find("input[placeholder='D6BE??8E']").Change("ZZ");
        cut.FindAll("button").First(b => b.TextContent == "Apply").Click();
        Assert.Contains("'ZZ' is not a hex byte or ??", cut.Find(".error").TextContent); // same text as the MCP tools
    }

    [Fact]
    public async Task LiveSelectingARowShowsDetailsAndHexDump()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<Live>();
        cut.FindAll("table.grid tbody tr")[0].Click();
        Assert.Contains("Frame 5", cut.Find(".detail").TextContent);
        Assert.Contains("0000  D6 BE 89 8E", cut.Find(".detail pre.hex").TextContent);
    }

    [Fact]
    public async Task LiveStartStopMarkAndClearCallTheEngine()
    {
        await using var rig = await RigWithBleFramesAsync(2);
        var cut = Render<Live>();
        cut.FindAll("button").First(b => b.TextContent == "Stop").Click();
        Assert.True(await Polling.UntilAsync(() => !(bool)rig.Engine.Status()["running"]!.GetValue<bool>()));
        cut.Find("input[placeholder='label, Enter']").Input("hello");
        cut.FindAll("button").First(b => b.TextContent == "Mark").Click();
        Assert.Equal(3, rig.Engine.LastSeq);
        cut.FindAll("button").First(b => b.TextContent == "Clear buffer").Click();
        Assert.Empty(cut.FindAll("table.grid tbody tr"));
    }

    [Fact]
    public async Task LiveTableNeverRendersMoreThanTheRowLimit()
    {
        await using var rig = await RigWithBleFramesAsync(700);
        var cut = Render<Live>();
        Assert.Equal(200, cut.FindAll("table.grid tbody tr").Count);
        Assert.Contains("200 of 700", cut.Markup);
    }

    [Fact]
    public async Task DevicesListsWhatWasSeen()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<Devices>();
        Assert.Equal(2, cut.FindAll("table.grid tbody tr").Count);
        Assert.Contains("11:22:33:44:55:66", cut.Markup);
        Assert.Contains("Test", cut.Markup);
    }

    [Fact]
    public async Task ConfigureAppliesValuesAndShowsEngineErrors()
    {
        await using var rig = await RigWithBleFramesAsync(1);
        var cut = Render<Configure>();
        var dwell = cut.FindAll("input").First(i => i.GetAttribute("value") == "300");
        dwell.Change("99999");
        cut.FindAll("button").First(b => b.TextContent == "Apply").Click();
        Assert.Contains("'dwell_ms' must be 0..60000", cut.Find(".error").TextContent);
        cut.FindAll("input").First(i => i.GetAttribute("value") == "99999").Change("250");
        cut.FindAll("button").First(b => b.TextContent == "Apply").Click();
        Assert.Equal(250L, Json.AsLong(rig.Engine.Status()["config"]!["dwell_ms"]!));
    }

    [Fact]
    public async Task ConfigureSaveUsesTheSaver()
    {
        await using var rig = await EngineRig.CreateAsync();
        var saver = new FakeSaver();
        Services.AddSingleton(ContextFor(rig, saver));
        var cut = Render<Configure>();
        cut.FindAll("button").First(b => b.TextContent.StartsWith("Save as startup")).Click();
        Assert.NotNull(saver.Saved);
        Assert.Contains("saved", cut.Find(".info").TextContent);
    }

    [Fact]
    public async Task RecordingsCanRecordAndListFiles()
    {
        await using var rig = await RigWithBleFramesAsync(1);
        var cut = Render<Recordings>();
        cut.Find("input").Input("ui-test");
        cut.FindAll("button").First(b => b.TextContent == "Start recording").Click();
        rig.Dongle.EmitBle(9000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(2));
        cut.FindAll("button").First(b => b.TextContent == "Stop recording").Click();
        Assert.Contains("Wrote 1 frames", cut.Find(".info").TextContent);
        Assert.Single(cut.FindAll("table.grid tbody tr"));
        Assert.Contains("href=\"download/ui-test-", cut.Markup);
    }

    [Fact]
    public async Task StatusShowsEndpointAndCounters()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<StatusPage>();
        Assert.Contains("http://127.0.0.1:8780/mcp", cut.Markup);
        Assert.Contains("token required", cut.Markup);
        Assert.Contains("MQTT is off", cut.Markup);
    }

    [Fact]
    public async Task StatusBarShowsLinkAndMode()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<StatusBar>();
        Assert.Contains("link: connected", cut.Markup);
        Assert.Contains("running", cut.Markup);
    }

    [Fact]
    public async Task LiveRefreshStaysCheapWithAHugeBuffer()
    {
        await using var rig = await EngineRig.CreateAsync(bufferFrames: 200_000);
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        const int count = 150_000;
        for (var i = 0; i < count; i++)
        {
            rig.Dongle.EmitBle(1000 + i, 37, -50, 1, 0, Lines.AdvIndTest);
        }

        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= count, 60_000));
        Services.AddSingleton(ContextFor(rig));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var cut = Render<Live>(); // includes the first read of the newest 200 rows out of 150000
        watch.Stop();
        Assert.Equal(200, cut.FindAll("table.grid tbody tr").Count);
        Assert.True(watch.ElapsedMilliseconds < 500, $"first render took {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        rig.Dongle.EmitBle(9_000_000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(count + 1));
        var frames = rig.Engine.GetFrames(0, 200, new System.Text.Json.Nodes.JsonObject(), "desc");
        watch.Stop();
        Assert.Equal(200, frames.Frames.Count);
        Assert.True(watch.ElapsedMilliseconds < 250, $"refresh read took {watch.ElapsedMilliseconds} ms");
    }
}
