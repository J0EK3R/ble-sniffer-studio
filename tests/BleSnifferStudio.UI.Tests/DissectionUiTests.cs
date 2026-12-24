// Component tests of the protocol tree, the byte view, the Info column and the Connections page.

using BleSnifferStudio.Engine;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using BleSnifferStudio.UI.Pages;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

/// <summary>
/// Tests with the simulated GATT connection played into a real engine.
/// </summary>
public sealed class DissectionUiTests : BunitContext
{
    private async Task<EngineRig> RigWithConnectionAsync()
    {
        var rig = await EngineRig.CreateAsync();
        await rig.Engine.ConfigureAsync(new() { ["mode"] = "ble" }, true);
        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions(), 1_000_000))
        {
            rig.Dongle.Emit(line.Line);
        }

        Assert.True(await Polling.UntilAsync(() => rig.Engine.Dissection!.Connections().Any(c => c.Reason == "terminate")));
        Services.AddLocalization().AddSingleton(new StudioContext(rig.Engine, new ActivityLog(),
            new StudioInfoView("http://127.0.0.1:8780/mcp", true, "Listening", rig.Dir, null), null, null, null, 3_600_000)); // no refresh tick
        return rig;
    }

    // The newest rows are connection events; pick a packet row.
    private static void SelectFirstBleRow(IRenderedComponent<Live> cut) =>
        cut.FindAll("table.grid tbody tr").First(r => r.TextContent.Contains("ATT")).Click();

    [Fact]
    public async Task InfoColumnShowsProtocolSummaries()
    {
        await using var rig = await RigWithConnectionAsync();
        var cut = Render<Live>();
        Assert.Contains("Read By Group Type", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ClickingARowShowsTheTreeAndNodeClickHighlightsItsBytes()
    {
        await using var rig = await RigWithConnectionAsync();
        var cut = Render<Live>();
        SelectFirstBleRow(cut);
        Assert.NotEmpty(cut.FindAll("ul.ftree li"));
        Assert.NotEmpty(cut.FindAll(".hexgrid .b"));
        Assert.Empty(cut.FindAll(".hexgrid .b.hl"));
        cut.FindAll(".ftext").First(n => n.TextContent.Contains("Access Address")).Click();
        Assert.Equal(4, cut.FindAll(".hexgrid .b.hl").Count);
    }

    [Fact]
    public async Task ClickingAByteSelectsTheInnermostNode()
    {
        await using var rig = await RigWithConnectionAsync();
        var cut = Render<Live>();
        SelectFirstBleRow(cut);
        cut.Find(".hexgrid .b[data-i='0']").Click();
        Assert.Contains("Access Address", cut.Find(".fnode.sel").TextContent);
    }

    [Fact]
    public async Task ReassembledMessageHasItsOwnTab()
    {
        await using var rig = await RigWithConnectionAsync();
        var cut = Render<Live>();
        var row = cut.FindAll("table.grid tbody tr").First(r => r.TextContent.Contains("Read By Type Response"));
        row.Click();
        Assert.Contains(cut.FindAll(".tabs button"), b => b.TextContent.Contains("Reassembled"));
    }

    [Fact]
    public async Task ConnectionsPageListsTheConnectionAndItsAttributes()
    {
        await using var rig = await RigWithConnectionAsync();
        var cut = Render<Connections>();
        var rows = cut.FindAll("table[aria-label='connections'] tbody tr");
        Assert.Single(rows);
        Assert.Contains("terminate", rows[0].TextContent);
        rows[0].Click();
        Assert.Contains("Sim Hub", cut.Markup);
        Assert.True(cut.FindAll("table[aria-label='attributes'] tbody tr").Count > 5);
    }

    [Fact]
    public async Task ConnectionsPageSaysSoWhenThereIsNoConnection()
    {
        await using var rig = await EngineRig.CreateAsync();
        Services.AddLocalization().AddSingleton(new StudioContext(rig.Engine, new ActivityLog(),
            new StudioInfoView(null, false, "", rig.Dir, null), null, null, null, 3_600_000));
        var cut = Render<Connections>();
        Assert.Contains("No connection seen yet", cut.Markup);
    }

    [Fact]
    public async Task DisplayFilterNarrowsTheRowsAndShowsErrorsWithThePosition()
    {
        await using var rig = await RigWithConnectionAsync();
        var cut = Render<Live>();
        var before = cut.FindAll("table.grid tbody tr").Count;
        cut.Find("input[aria-label='display filter']").Input("att.opcode == 0x1B");
        cut.FindAll("button").First(b => b.TextContent == "Apply display filter").Click();
        var rows = cut.FindAll("table.grid tbody tr");
        Assert.NotEmpty(rows);
        Assert.True(rows.Count < before);
        Assert.All(rows, r => Assert.Contains("Notification", r.TextContent));
        cut.Find("input[aria-label='display filter']").Input("att.opcod == 1");
        cut.FindAll("button").First(b => b.TextContent == "Apply display filter").Click();
        Assert.Contains("did you mean 'att.opcode'", cut.Find("[role=alert]").TextContent);
    }

    [Fact]
    public async Task ExportDecodedWritesAFileAndTellsWhere()
    {
        await using var rig = await RigWithConnectionAsync();
        var cut = Render<Live>();
        cut.FindAll("button").First(b => b.TextContent == "Export decoded").Click();
        Assert.Contains("Exported", cut.Find(".info").TextContent);
        Assert.Single(Directory.GetFiles(rig.Dir, "decoded-*.txt"));
    }
}
