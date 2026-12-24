// Component tests of the pages against a real engine with the simulated dongle.

using BleSnifferStudio.Engine;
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

    // The refresh timer is switched off: a tick re-renders the page and replaces the event handlers of its elements, so an element
    // looked up before the tick would receive its event with a stale handler id. The tests drive the pages themselves.
    private static StudioContext ContextFor(EngineRig rig, FakeSaver? saver = null, IFileActions? files = null) => new(rig.Engine, new ActivityLog(),
        new StudioInfoView("http://127.0.0.1:8780/mcp", true, "Listening", rig.Dir, null), null, saver, files, NoRefreshMs);

    private const int NoRefreshMs = 3_600_000;

    // Records the paths the desktop shell was asked to show.
    private sealed class FakeFiles : IFileActions
    {
        public List<string> Shown { get; } = [];

        public void ShowInFolder(string path) => Shown.Add(path);
    }

    private async Task<EngineRig> RigWithBleFramesAsync(int count = 5)
    {
        var rig = await EngineRig.CreateAsync();
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        for (var i = 0; i < count; i++)
        {
            rig.Dongle.EmitBle(1000 + i * 1000, 37, -50, 1, 0, i % 2 == 0 ? Lines.AdvIndTest : Lines.AdvIndNoName);
        }

        Assert.True(await rig.WaitSeqAsync(count));
        Services.AddLocalization().AddSingleton(ContextFor(rig));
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
    public async Task LiveSaysSoWhenTheFilterMatchesNothingInTheExaminedFrames()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<Live>();
        cut.FindAll("input").First(i => i.Parent!.TextContent.StartsWith("name")).Change("nobody");
        cut.FindAll("button").First(b => b.TextContent == "Apply").Click();
        Assert.Empty(cut.FindAll("table.grid tbody tr"));
        Assert.Contains("no match in the newest 5 frames", cut.Find(".nomatch").TextContent);
        Assert.DoesNotContain("older frames", cut.Find(".nomatch").TextContent); // everything was examined
    }

    [Fact]
    public async Task LiveMentionsOlderFramesThatAreNotExamined()
    {
        const int total = SnifferEngine.NewestScanWindow + 100;
        await using var rig = await EngineRig.CreateAsync(bufferFrames: 30_000);
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        for (var i = 0; i < total; i++)
        {
            rig.Dongle.EmitBle(1000 + i, 37, -50, 1, 0, Lines.AdvIndNoName);
        }

        Assert.True(await rig.WaitSeqAsync(total));
        Services.AddLocalization().AddSingleton(ContextFor(rig));
        var cut = Render<Live>();
        cut.FindAll("input").First(i => i.Parent!.TextContent.StartsWith("name")).Change("nobody");
        cut.FindAll("button").First(b => b.TextContent == "Apply").Click();
        Assert.Contains($"no match in the newest {SnifferEngine.NewestScanWindow} frames (older frames are not examined", cut.Find(".nomatch").TextContent);
    }

    [Fact]
    public async Task LiveSelectingARowShowsDetailsAndHexDump()
    {
        await using var rig = await RigWithBleFramesAsync();
        var cut = Render<Live>();
        cut.FindAll("table.grid tbody tr")[0].Click();
        Assert.Contains("Frame 5", cut.Find(".detail").TextContent);
        Assert.Contains("D6 BE 89 8E", string.Join(' ', cut.FindAll(".detail .hexgrid .b").Take(4).Select(b => b.TextContent)));
    }

    [Fact]
    public async Task LiveStartStopMarkAndClearCallTheEngine()
    {
        await using var rig = await RigWithBleFramesAsync(2);
        var cut = Render<Live>();
        await cut.FindAll("button").First(b => b.TextContent == "Stop").ClickAsync();
        Assert.True(await Polling.UntilAsync(() => !(bool)rig.Engine.Status()["running"]!.GetValue<bool>()));
        cut.Find("input[placeholder='label, Enter']").Input("hello");
        // the Mark button is enabled by the re-render after the input: wait for it instead of assuming
        cut.WaitForAssertion(() => Assert.False(cut.FindAll("button").First(b => b.TextContent == "Mark").HasAttribute("disabled")));
        await cut.FindAll("button").First(b => b.TextContent == "Mark").ClickAsync();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq == 3)); // the mark is appended asynchronously
        await cut.FindAll("button").First(b => b.TextContent == "Clear buffer").ClickAsync();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("table.grid tbody tr")));
    }

    [Fact]
    public async Task LiveTableNeverRendersMoreThanTheRowLimit()
    {
        await using var rig = await RigWithBleFramesAsync(700);
        var cut = Render<Live>();
        Assert.Equal(200, cut.FindAll("table.grid tbody tr").Count);
        Assert.Contains("200 matching frames shown", cut.Markup);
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
        await cut.FindAll("button").First(b => b.TextContent == "Apply").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("'dwell_ms' must be 0..60000", cut.Find(".error").TextContent));
        cut.FindAll("input").First(i => i.GetAttribute("value") == "99999").Change("250");
        await cut.FindAll("button").First(b => b.TextContent == "Apply").ClickAsync();
        cut.WaitForAssertion(() => Assert.Equal(250L, Json.AsLong(rig.Engine.Status()["config"]!["dwell_ms"]!)));
    }

    [Fact]
    public async Task ConfigureSaveUsesTheSaver()
    {
        await using var rig = await EngineRig.CreateAsync();
        var saver = new FakeSaver();
        Services.AddLocalization().AddSingleton(ContextFor(rig, saver));
        var cut = Render<Configure>();
        await cut.FindAll("button").First(b => b.TextContent.StartsWith("Save as startup")).ClickAsync();
        cut.WaitForAssertion(() => Assert.NotNull(saver.Saved));
        cut.WaitForAssertion(() => Assert.Contains("saved", cut.Find(".info").TextContent));
    }

    [Fact]
    public async Task RecordingsCanRecordAndListFiles()
    {
        await using var rig = await RigWithBleFramesAsync(1);
        var cut = Render<Recordings>();
        cut.Find("input").Input("ui-test");
        await cut.FindAll("button").First(b => b.TextContent == "Start recording").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("button"), b => b.TextContent == "Stop recording")); // the page switched to the running state
        rig.Dongle.EmitBle(9000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(2));
        await cut.FindAll("button").First(b => b.TextContent == "Stop recording").ClickAsync();
        cut.WaitForAssertion(() => Assert.Contains("Wrote 1 frames", cut.Find(".info").TextContent));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("table.grid tbody tr")));
        Assert.Contains("href=\"download/ui-test-", cut.Markup); // a browser session downloads
        Assert.DoesNotContain("Show in folder", cut.Markup);
    }

    [Fact]
    public async Task RecordingsInTheDesktopWindowShowTheFileInTheFolder()
    {
        await using var rig = await EngineRig.CreateAsync();
        rig.Engine.RecordStart("desk", "pcapng");
        rig.Engine.RecordStop();
        var files = new FakeFiles();
        Services.AddLocalization().AddSingleton(ContextFor(rig, files: files));
        var cut = Render<Recordings>();
        Assert.DoesNotContain("download/", cut.Markup); // the link would not work inside the WebView
        cut.FindAll("button").First(b => b.TextContent == "Show in folder").Click();
        var shown = Assert.Single(files.Shown);
        Assert.StartsWith(Path.Combine(rig.Dir, "desk-"), shown);
    }

    [Fact]
    public async Task RecordingsShowWhyARecordingWasStopped()
    {
        await using var rig = await RigWithBleFramesAsync(1);
        rig.Engine.Recorder.WriterFactory = (_, _, _, _) => new FailingWriter();
        rig.Engine.RecordStart("doomed", "pcapng");
        rig.Dongle.EmitBle(9000, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await rig.WaitSeqAsync(2));
        var cut = Render<Recordings>();
        Assert.Contains("disk full", cut.Find(".error").TextContent);
        Assert.Contains("disk full", Render<StatusBar>().Markup);
    }

    // Packet writer whose disk is full.
    private sealed class FailingWriter : BleSnifferStudio.Recording.IPacketWriter
    {
        public void WritePacket(long tsUs, byte[] payload, string? comment) => throw new IOException("disk full");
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

    /// <summary>
    /// The work of a refresh is bounded by the scan window, not by the buffer size (counted, not timed: wall-clock
    /// limits are unreliable on shared build machines).
    /// </summary>
    [Fact]
    public async Task LiveRefreshWorkDoesNotGrowWithTheBuffer()
    {
        const int count = SnifferEngine.NewestScanWindow + 10_000;
        await using var rig = await EngineRig.CreateAsync(bufferFrames: 60_000);
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        for (var i = 0; i < count; i++)
        {
            rig.Dongle.EmitBle(1000 + i, 37, -50, 1, 0, Lines.AdvIndTest);
        }

        Assert.True(await rig.WaitSeqAsync(count));
        Services.AddLocalization().AddSingleton(ContextFor(rig));
        var cut = Render<Live>();
        Assert.Equal(200, cut.FindAll("table.grid tbody tr").Count);
        Assert.Equal(SnifferEngine.NewestScanWindow, rig.Engine.GetNewestFrames(200, new System.Text.Json.Nodes.JsonObject()).Scanned);
        Assert.Contains($"looked at the newest {SnifferEngine.NewestScanWindow}", cut.Markup);
    }
}
