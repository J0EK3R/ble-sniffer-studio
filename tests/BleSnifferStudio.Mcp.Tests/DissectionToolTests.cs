// Tests of the read-only dissection tools: dissect_frame, get_connections, get_gatt_map and the unchanged 16 original tools.

using System.Text.Json.Nodes;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BleSnifferStudio.Mcp.Tests;

/// <summary>
/// The dissection tools against an engine that replays the simulated GATT connection.
/// </summary>
public class DissectionToolTests
{
    private static McpDispatcher Dispatcher(EngineRig rig, Limits? limits = null) =>
        new(new ToolContext(rig.Engine, limits ?? new Limits(), null), NullLogger.Instance);

    private static async Task<(JsonNode Payload, bool IsError)> Call(McpDispatcher d, string tool, JsonObject? args = null)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() },
        };
        var reply = await d.HandleMessageAsync(message, CancellationToken.None);
        var result = reply!["result"]!;
        return (JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!, result["isError"]!.GetValue<bool>());
    }

    // Plays the whole scenario into the engine and waits until the connection has ended.
    private static async Task<EngineRig> RigWithConnectionAsync()
    {
        var rig = await EngineRig.CreateAsync();
        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions(), 1_000_000))
        {
            rig.Dongle.Emit(line.Line);
        }

        Assert.True(await Polling.UntilAsync(() => rig.Engine.Dissection!.Connections().Any(c => c.Reason == "terminate")));
        return rig;
    }

    [Fact]
    public async Task ToolListKeepsTheOriginalSixteenAndAppendsTheDissectionTools()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        var reply = await d.HandleMessageAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/list" }, CancellationToken.None);
        var names = reply!["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Equal(21, names.Count);
        Assert.Equal(Tools.Build().Select(t => t.Name), names.Take(16));
        Assert.Equal(["dissect_frame", "get_connections", "get_gatt_map", "get_decoded_frames", "export_decoded"], names.Skip(16));
    }

    [Fact]
    public async Task DissectFrameBySequenceNumberReturnsTheTree()
    {
        await using var rig = await RigWithConnectionAsync();
        var d = Dispatcher(rig);
        var connection = rig.Engine.Dissection!.Connections().Single();
        var (answer, isError) = await Call(d, "dissect_frame", new JsonObject { ["seq"] = connection.FirstSeq + 5 });
        Assert.False(isError, answer.ToJsonString());
        Assert.False(string.IsNullOrEmpty(answer["summary"]?.GetValue<string>()));
        Assert.NotEmpty(answer["tree"]!.AsArray());
    }

    [Fact]
    public async Task DissectFrameByHexWorksWithoutTheBuffer()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        var (answer, isError) = await Call(d, "dissect_frame", new JsonObject { ["hex"] = Lines.AdvIndTest });
        Assert.False(isError, answer.ToJsonString());
        Assert.Contains("ADV_IND", answer["summary"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"seq\": 999999}")]
    [InlineData("{\"hex\": \"abc\"}")]
    [InlineData("{\"hex\": \"zz\"}")]
    public async Task DissectFrameReportsUsableErrors(string json)
    {
        await using var rig = await EngineRig.CreateAsync();
        var (answer, isError) = await Call(Dispatcher(rig), "dissect_frame", JsonNode.Parse(json)!.AsObject());
        Assert.True(isError);
        Assert.NotNull(answer["error"]);
    }

    [Fact]
    public async Task DissectFrameAnswerRespectsTheSizeCap()
    {
        await using var rig = await RigWithConnectionAsync();
        var d = Dispatcher(rig, new Limits(MaxResponseChars: 2000));
        var connection = rig.Engine.Dissection!.Connections().Single();
        var (answer, isError) = await Call(d, "dissect_frame", new JsonObject { ["seq"] = connection.FirstSeq, ["tree_depth"] = 8, ["max_nodes"] = 200 });
        Assert.False(isError);
        Assert.True(answer.ToJsonString().Length <= 2000);
    }

    [Fact]
    public async Task GetConnectionsAndGattMapDescribeTheSimulatedDevice()
    {
        await using var rig = await RigWithConnectionAsync();
        var d = Dispatcher(rig);
        var (connections, _) = await Call(d, "get_connections");
        var first = connections["connections"]![0]!;
        Assert.Equal("terminate", first["reason"]!.GetValue<string>());
        Assert.True(first["gatt_entries"]!.GetValue<int>() > 5);
        var (map, isError) = await Call(d, "get_gatt_map", new JsonObject { ["address"] = first["peer"]!.GetValue<string>() });
        Assert.False(isError, map.ToJsonString());
        Assert.Equal(ConnectionScenario.DeviceName, map["device_name"]!.GetValue<string>());
        Assert.Contains(map["entries"]!.AsArray(), e => e!["handle"]!.GetValue<int>() == 0x0C);
    }

    [Fact]
    public async Task GetGattMapOfAnUnknownDeviceIsAnErrorWithAHint()
    {
        await using var rig = await EngineRig.CreateAsync();
        var (answer, isError) = await Call(Dispatcher(rig), "get_gatt_map", new JsonObject { ["address"] = "AA:BB:CC:DD:EE:FF" });
        Assert.True(isError);
        Assert.Contains("get_connections", answer["hint"]!.GetValue<string>());
    }

    [Fact]
    public async Task StatusReportsTheDissectionCounters()
    {
        await using var rig = await EngineRig.CreateAsync();
        var (status, _) = await Call(Dispatcher(rig), "status");
        Assert.NotNull(status["dissect"]);
    }

    [Fact]
    public async Task GetDecodedFramesFiltersWithTheDisplayFilter()
    {
        await using var rig = await RigWithConnectionAsync();
        var d = Dispatcher(rig);
        var (answer, isError) = await Call(d, "get_decoded_frames", new JsonObject { ["dfilter"] = "att.opcode == 0x1B", ["limit"] = 100 });
        Assert.False(isError, answer.ToJsonString());
        var frames = answer["frames"]!.AsArray();
        Assert.NotEmpty(frames);
        Assert.All(frames, f => Assert.Contains("Notification", f!["summary"]!.GetValue<string>()));
        Assert.False(answer["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public async Task GetDecodedFramesBoundsTheScanAndContinuesWithNextSeq()
    {
        await using var rig = await RigWithConnectionAsync();
        var d = Dispatcher(rig);
        var (first, _) = await Call(d, "get_decoded_frames", new JsonObject { ["max_scan"] = 20, ["limit"] = 100 });
        Assert.Equal(20, first["scanned"]!.GetValue<int>());
        Assert.True(first["truncated"]!.GetValue<bool>());
        var (second, _) = await Call(d, "get_decoded_frames", new JsonObject { ["max_scan"] = 20, ["limit"] = 100, ["since"] = first["next_seq"]!.GetValue<long>() });
        Assert.True(second["frames"]![0]!["seq"]!.GetValue<long>() > first["next_seq"]!.GetValue<long>());
    }

    [Fact]
    public async Task GetDecodedFramesNewestOrderReturnsTheLastMatches()
    {
        await using var rig = await RigWithConnectionAsync();
        var (answer, _) = await Call(Dispatcher(rig), "get_decoded_frames", new JsonObject { ["order"] = "desc", ["limit"] = 3, ["dfilter"] = "proto == \"att\"" });
        var seqs = answer["frames"]!.AsArray().Select(f => f!["seq"]!.GetValue<long>()).ToList();
        Assert.Equal(3, seqs.Count);
        Assert.Equal(seqs.OrderByDescending(x => x), seqs);
    }

    [Fact]
    public async Task BadDisplayFilterIsAToolErrorWithPositionAndHint()
    {
        await using var rig = await EngineRig.CreateAsync();
        var (answer, isError) = await Call(Dispatcher(rig), "get_decoded_frames", new JsonObject { ["dfilter"] = "att.opcod == 1" });
        Assert.True(isError);
        Assert.Contains("did you mean 'att.opcode'", answer["error"]!.GetValue<string>());
        Assert.Contains("position 0", answer["error"]!.GetValue<string>());
        Assert.NotNull(answer["hint"]);
    }

    [Theory]
    [InlineData("jsonl", ".jsonl")]
    [InlineData("text", ".txt")]
    [InlineData("csv", ".csv")]
    public async Task ExportDecodedWritesTheSummariesToTheRecordingsFolder(string format, string extension)
    {
        await using var rig = await RigWithConnectionAsync();
        var (answer, isError) = await Call(Dispatcher(rig), "export_decoded", new JsonObject { ["name"] = "dec", ["format"] = format, ["dfilter"] = "att.opcode == 0x1B" });
        Assert.False(isError, answer.ToJsonString());
        var file = answer["file"]!.GetValue<string>();
        Assert.EndsWith(extension, file);
        Assert.Equal(rig.Dir, Path.GetDirectoryName(answer["path"]!.GetValue<string>()));
        var lines = File.ReadAllLines(answer["path"]!.GetValue<string>());
        Assert.Equal(answer["frames"]!.GetValue<int>() + (format == "csv" ? 1 : 0), lines.Length);
        Assert.All(lines.Skip(format == "csv" ? 1 : 0), l => Assert.Contains("Notification", l));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/b")]
    [InlineData("")]
    public async Task ExportDecodedRejectsUnsafeNames(string name)
    {
        await using var rig = await EngineRig.CreateAsync();
        var (answer, isError) = await Call(Dispatcher(rig), "export_decoded", new JsonObject { ["name"] = name });
        Assert.True(isError);
        Assert.Contains("name must be", answer["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task ExportDecodedLeavesNoPartialFileWhenCancelled()
    {
        await using var rig = await RigWithConnectionAsync();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => BleSnifferStudio.Dissection.DecodedExport.Write(rig.Engine, rig.Engine.Dissection!,
            BleSnifferStudio.SystemClock.Instance, "cut", "text", null, null, 0, 1000, 1000, cts.Token));
        Assert.Empty(Directory.GetFiles(rig.Dir, "cut-*"));
    }

    [Fact]
    public async Task ExportDecodedStopsAtTheFrameLimitAndSaysSo()
    {
        await using var rig = await RigWithConnectionAsync();
        var (answer, isError) = await Call(Dispatcher(rig), "export_decoded", new JsonObject { ["name"] = "few", ["format"] = "text", ["limit"] = 3 });
        Assert.False(isError, answer.ToJsonString());
        Assert.Equal(3, File.ReadAllLines(answer["path"]!.GetValue<string>()).Length);
        Assert.True(answer["truncated"]!.GetValue<bool>());
        Assert.False(answer["byte_limit_reached"]!.GetValue<bool>());
        Assert.Empty(Directory.GetFiles(rig.Dir, "*.part"));
    }
}
