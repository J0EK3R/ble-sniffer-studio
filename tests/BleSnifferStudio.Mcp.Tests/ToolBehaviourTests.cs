// Behaviour of the dispatcher and the tools against a real engine with a simulated dongle.

using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BleSnifferStudio.Mcp.Tests;

public class ToolBehaviourTests
{
    private static McpDispatcher Dispatcher(EngineRig rig, Limits? limits = null) =>
        new(new ToolContext(rig.Engine, limits ?? new Limits(), null), NullLogger.Instance);

    private static async Task<JsonNode?> Rpc(McpDispatcher d, string method, JsonObject? p = null)
    {
        var msg = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method };
        if (p is not null)
        {
            msg["params"] = p;
        }

        return await d.HandleMessageAsync(msg, CancellationToken.None);
    }

    // Calls a tool, returns (payload, isError).
    private static async Task<(JsonNode Payload, bool IsError)> Call(McpDispatcher d, string tool, JsonObject? args = null)
    {
        var reply = await Rpc(d, "tools/call", new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() });
        var result = reply!["result"]!;
        return (JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!, result["isError"]!.GetValue<bool>());
    }

    private static async Task Feed(EngineRig rig, int count)
    {
        for (var i = 0; i < count; i++)
        {
            rig.Dongle.EmitBle(1000 + i * 1000, 37, -50, 1, 0, Lines.AdvIndTest);
        }

        Assert.True(await rig.WaitSeqAsync(count));
    }

    [Fact]
    public async Task InitializeNegotiatesProtocolVersion()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        var known = await Rpc(d, "initialize", new JsonObject { ["protocolVersion"] = "2025-03-26" });
        Assert.Equal("2025-03-26", known!["result"]!["protocolVersion"]!.GetValue<string>());
        var unknown = await Rpc(d, "initialize", new JsonObject { ["protocolVersion"] = "1999-01-01" });
        Assert.Equal("2025-06-18", unknown!["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("ble-sniffer-studio", unknown["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Equal("{}", Json.Dumps((await Rpc(d, "ping"))!["result"]));
    }

    [Fact]
    public async Task ProtocolErrorsUseJsonRpcCodes()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        Assert.Equal(-32601, (await Rpc(d, "nope"))!["error"]!["code"]!.GetValue<int>());
        var unknownTool = await Rpc(d, "tools/call", new JsonObject { ["name"] = "nope" });
        Assert.Equal(-32602, unknownTool!["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32600, (await d.HandleMessageAsync(JsonNode.Parse("[1]"), default))!["error"]!["code"]!.GetValue<int>());
        Assert.Null(await d.HandleMessageAsync(JsonNode.Parse("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"), default));
    }

    [Fact]
    public async Task BodyHandlingCoversBatchesAndParseErrors()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        var bad = await d.HandleBodyAsync(Encoding.UTF8.GetBytes("{nope"), default);
        Assert.Equal(400, bad.Status);
        Assert.Contains("-32700", bad.Body);
        Assert.Equal(400, (await d.HandleBodyAsync("[]"u8.ToArray(), default)).Status);
        var notification = await d.HandleBodyAsync("{\"jsonrpc\":\"2.0\",\"method\":\"x\"}"u8.ToArray(), default);
        Assert.Equal(202, notification.Status);
        var batch = await d.HandleBodyAsync(
            "[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"method\":\"x\"},{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}]"u8.ToArray(), default);
        Assert.Equal(200, batch.Status);
        Assert.Equal(2, JsonNode.Parse(batch.Body!)!.AsArray().Count);
    }

    [Fact]
    public async Task ValidationErrorsAreToolResults()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        var (payload, isError) = await Call(d, "get_frames", new JsonObject { ["limit"] = 0 });
        Assert.True(isError);
        Assert.Contains("limit", payload["error"]!.GetValue<string>());
        var (unknown, unknownError) = await Call(d, "status", new JsonObject { ["bogus"] = 1 });
        Assert.True(unknownError);
        Assert.Contains("valid arguments", unknown["hint"]!.GetValue<string>());
    }

    [Fact]
    public async Task StatusAddsVersionImplAndMqttState()
    {
        await using var rig = await EngineRig.CreateAsync();
        var (status, isError) = await Call(Dispatcher(rig), "status");
        Assert.False(isError);
        Assert.Equal(StudioInfo.Version, status["version"]!.GetValue<string>());
        Assert.Equal("ble-sniffer-studio", status["impl"]!.GetValue<string>());
        Assert.False(status["mqtt"]!["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ConfigureStartGetFramesAndPaging()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        var (configured, bad) = await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        Assert.False(bad);
        Assert.True(configured["running"]!.GetValue<bool>(), configured.ToJsonString());
        await Feed(rig, 5);
        var (first, _) = await Call(d, "get_frames", new JsonObject { ["limit"] = 3 });
        Assert.Equal(3, first["count"]!.Num());
        var (second, _) = await Call(d, "get_frames", new JsonObject { ["since"] = first["next_seq"]!.Num() });
        Assert.Equal(2, second["count"]!.Num());
        Assert.False(second["truncated"]!.GetValue<bool>());
        var (desc, _) = await Call(d, "get_frames", new JsonObject { ["order"] = "desc", ["limit"] = 1 });
        Assert.Equal(5, desc["frames"]![0]!["seq"]!.Num());
    }

    [Fact]
    public async Task ConfigureRejectsWrongModeKeysWithToolError()
    {
        await using var rig = await EngineRig.CreateAsync();
        var (payload, isError) = await Call(Dispatcher(rig), "configure", new JsonObject { ["mode"] = "ble", ["address"] = "C1C2C3C4C5" });
        Assert.True(isError);
        Assert.False(string.IsNullOrEmpty(payload["error"]!.GetValue<string>()));
    }

    [Fact]
    public async Task MarkAndWaitForIsRaceFree()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        var (mark, _) = await Call(d, "mark", new JsonObject { ["label"] = "go" });
        var since = mark["seq"]!.Num();
        var wait = Call(d, "wait_for", new JsonObject
        {
            ["filter"] = new JsonObject { ["kind"] = "ble" }, ["since"] = since, ["timeout_s"] = 20,
        });
        await Feed(rig, 1);
        var (answer, isError) = await wait;
        Assert.False(isError);
        Assert.True(answer["matched"]!.GetValue<bool>());
        Assert.Equal(1, answer["count"]!.Num());
    }

    [Fact]
    public async Task WaitForTimeoutIsNotAnError()
    {
        await using var rig = await EngineRig.CreateAsync();
        var (answer, isError) = await Call(Dispatcher(rig), "wait_for", new JsonObject
        {
            ["filter"] = new JsonObject { ["kind"] = "ble" }, ["timeout_s"] = 0.05,
        });
        Assert.False(isError);
        Assert.False(answer["matched"]!.GetValue<bool>());
        Assert.True(answer["timed_out"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ResponseIsCappedAndNextSeqPointsAfterLastDelivered()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig, new Limits(MaxResponseChars: 2000));
        await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        await Feed(rig, 100);
        var (answer, _) = await Call(d, "get_frames", new JsonObject { ["limit"] = 100 });
        Assert.True(answer["truncated"]!.GetValue<bool>());
        Assert.True(answer["count"]!.Num() < 100);
        Assert.Equal(answer["frames"]![(int)answer["count"]!.Num() - 1]!["seq"]!.Num(), answer["next_seq"]!.Num());
        Assert.True(Json.Dumps(answer).Length <= 2000);
    }

    [Fact]
    public async Task DevicesRecordingsAndBufferTools()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        await Feed(rig, 3);
        var (devices, _) = await Call(d, "list_devices", new JsonObject { ["kind"] = "ble" });
        Assert.Single(devices["devices"]!.AsArray());
        var (saved, saveError) = await Call(d, "save_pcap", new JsonObject { ["name"] = "snap" });
        Assert.False(saveError);
        Assert.Equal(3, saved["frames"]!.Num());
        var (listed, _) = await Call(d, "list_recordings");
        Assert.Single(listed["recordings"]!.AsArray());
        var (_, badName) = await Call(d, "save_pcap", new JsonObject { ["name"] = "../x" });
        Assert.True(badName);
        var (cleared, _) = await Call(d, "clear_buffer");
        Assert.NotNull(cleared);
        var (after, _) = await Call(d, "list_devices");
        Assert.Empty(after["devices"]!.AsArray());
    }

    [Fact]
    public async Task RecordStartAndStop()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        var (started, isError) = await Call(d, "record_start", new JsonObject { ["name"] = "live" });
        Assert.False(isError, started.ToJsonString());
        await Feed(rig, 2);
        var (stopped, _) = await Call(d, "record_stop");
        Assert.Equal(2, stopped["frames"]!.Num());
    }

    [Fact]
    public async Task DisconnectAndConnectReportLinkState()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        var (down, _) = await Call(d, "disconnect");
        Assert.Equal("released", down["link"]!.GetValue<string>());
        var (up, _) = await Call(d, "connect");
        Assert.Equal("connected", up["link"]!.GetValue<string>());
    }

    [Fact]
    public async Task StartWhileReleasedReportsNotRunning()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        await Call(d, "disconnect");
        var (payload, isError) = await Call(d, "start");
        Assert.False(isError);
        Assert.False(payload["running"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ToolCalledEventFires()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = Dispatcher(rig);
        ToolCallRecord? seen = null;
        d.ToolCalled += r => seen = r;
        await Call(d, "status");
        Assert.Equal("status", seen!.Tool);
        Assert.False(seen.IsError);
    }
}
