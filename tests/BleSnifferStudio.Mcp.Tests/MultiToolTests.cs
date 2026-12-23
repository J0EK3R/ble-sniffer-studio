// The MCP surface with several dongles: tool list, the dongle argument, answers, and the unchanged single dongle list.

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BleSnifferStudio.Mcp.Tests;

public class MultiToolTests
{
    private static McpDispatcher Dispatcher(MultiRig rig) => new(new ToolContext(rig.Engine, new Limits(), null), NullLogger.Instance);

    private static async Task<(JsonNode Payload, bool IsError)> Call(McpDispatcher d, string tool, JsonObject? args = null)
    {
        var reply = await d.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() },
        }, CancellationToken.None);
        var result = reply!["result"]!;
        return (JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!, result["isError"]!.GetValue<bool>());
    }

    /// <summary>
    /// A single dongle lists exactly the classic tools, without list_dongles and without a dongle property.
    /// </summary>
    [Fact]
    public async Task SingleDongleListIsUnchanged()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = new McpDispatcher(new ToolContext(rig.Engine, new Limits(), null), NullLogger.Instance);
        Assert.DoesNotContain(d.Definitions, t => t.Name == "list_dongles");
        Assert.All(d.Definitions, t => Assert.False(t.Schema["properties"]!.AsObject().ContainsKey("dongle")));
        Assert.Equal(Tools.Build().Count + DissectionTools.Build().Count, d.Definitions.Count);
    }

    /// <summary>
    /// A single dongle server rejects a dongle argument like any argument that is not in its schema (same text as the
    /// Python bridge), instead of failing with "unknown dongle".
    /// </summary>
    [Fact]
    public async Task SingleDongleRejectsTheDongleArgumentAsUnknown()
    {
        await using var rig = await EngineRig.CreateAsync();
        var d = new McpDispatcher(new ToolContext(rig.Engine, new Limits(), null), NullLogger.Instance);
        var (payload, isError) = await Call(d, "status", new JsonObject { ["dongle"] = "zz" });
        Assert.True(isError);
        Assert.Equal("unknown argument 'dongle'", payload["error"]!.GetValue<string>());
    }

    /// <summary>
    /// Several dongles add list_dongles and the optional dongle argument to the control tools.
    /// </summary>
    [Fact]
    public async Task SeveralDonglesAddTheArgumentAndTheTool()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var d = Dispatcher(rig);
        Assert.Equal("list_dongles", d.Definitions[^1].Name);
        var withArgument = d.Definitions.Where(t => t.Schema["properties"]!.AsObject().ContainsKey("dongle")).Select(t => t.Name).ToList();
        Assert.Equal(["status", "configure", "start", "stop", "follow_device", "record_start", "save_pcap", "disconnect", "connect"], withArgument);
        Assert.DoesNotContain(d.Definitions, t => t.Name == "get_frames" && t.Schema["properties"]!.AsObject().ContainsKey("dongle")); // that is a filter key
        Assert.Contains("list_dongles", (await d.HandleMessageAsync(JsonNode.Parse("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}"""), default))!["result"]!["instructions"]!.GetValue<string>());
    }

    /// <summary>
    /// list_dongles shows every dongle; status has the classic keys of the first dongle plus the list; status with a dongle is that dongle's classic answer.
    /// </summary>
    [Fact]
    public async Task ListAndStatusShapes()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var d = Dispatcher(rig);
        var list = (await Call(d, "list_dongles")).Payload;
        Assert.Equal(["d1", "d2"], list["dongles"]!.AsArray().Select(x => x!["id"]!.GetValue<string>()));
        Assert.Equal("connected", list["dongles"]![0]!["link"]!.GetValue<string>());
        Assert.NotNull(list["candidates"]);

        var status = (await Call(d, "status")).Payload;
        Assert.Equal(2, status["dongles"]!.AsArray().Count);
        Assert.NotNull(status["fw"]);
        Assert.Equal("connected", status["link"]!.GetValue<string>());
        var one = (await Call(d, "status", new JsonObject { ["dongle"] = "d2" })).Payload;
        Assert.Equal("d2", one["dongle"]!.GetValue<string>());
        Assert.Null(one["dongles"]);
        Assert.NotNull(one["counters"]);
    }

    /// <summary>
    /// A control call without dongle acts on all of them; with a dongle on that one; an unknown id is a tool error naming the valid ones.
    /// </summary>
    [Fact]
    public async Task ControlCallsAndErrors()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var d = Dispatcher(rig);
        var all = (await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true })).Payload;
        Assert.True(all["applied"]!.GetValue<bool>());
        Assert.True(all["dongles"]!["d1"]!["applied"]!.GetValue<bool>());
        Assert.True(rig.Set.Dongles[0].Running && rig.Set.Dongles[1].Running);

        var stopOne = (await Call(d, "stop", new JsonObject { ["dongle"] = "d1" })).Payload;
        Assert.Equal("d1", stopOne["dongle"]!.GetValue<string>());
        Assert.False(rig.Set.Dongles[0].Running);
        Assert.True(rig.Set.Dongles[1].Running);

        var (error, isError) = await Call(d, "start", new JsonObject { ["dongle"] = "zz" });
        Assert.True(isError);
        Assert.Contains("valid ids: d1, d2", error.ToJsonString());
    }

    /// <summary>
    /// A partial failure: the silent dongle is reported under its id, the call still succeeds for the other one.
    /// </summary>
    [Fact]
    public async Task PartialFailureIsReportedPerDongle()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        rig.Set.Dongles[1].Silent = true;
        var (answer, isError) = await Call(Dispatcher(rig), "start");
        Assert.False(isError);
        Assert.False(answer["applied"]!.GetValue<bool>());
        Assert.NotNull(answer["dongles"]!["d2"]!["error"]);
    }

    /// <summary>
    /// follow_device without a dongle chooses one and names it; frames and connections carry their dongle; the dongle filter works in wait_for / get_frames.
    /// </summary>
    [Fact]
    public async Task FollowFramesAndFilter()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var d = Dispatcher(rig);
        await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        var follow = (await Call(d, "follow_device", new JsonObject { ["address"] = "AA:BB:CC:DD:EE:01" })).Payload;
        Assert.Equal("d1", follow["dongle"]!.GetValue<string>());
        rig.Set.Dongles[1].EmitBle(10, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 1));
        var frames = (await Call(d, "get_frames", new JsonObject { ["filter"] = new JsonObject { ["kind"] = "ble", ["dongle"] = "d2" } })).Payload;
        Assert.Equal("d2", frames["frames"]![0]!["dongle"]!.GetValue<string>());
        var none = (await Call(d, "get_frames", new JsonObject { ["filter"] = new JsonObject { ["kind"] = "ble", ["dongle"] = "d1" } })).Payload;
        Assert.Equal(0, none["count"]!.GetValue<int>());
        var wait = (await Call(d, "wait_for", new JsonObject { ["filter"] = new JsonObject { ["dongle"] = "d2" }, ["since"] = 0, ["timeout_s"] = 1 })).Payload;
        Assert.True(wait["matched"]!.GetValue<bool>());
    }

    /// <summary>
    /// disconnect / connect with a dongle touch that dongle only and answer with its link.
    /// </summary>
    [Fact]
    public async Task DisconnectOneDongle()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var d = Dispatcher(rig);
        var released = (await Call(d, "disconnect", new JsonObject { ["dongle"] = "d2" })).Payload;
        Assert.Equal("released", released["link"]!.GetValue<string>());
        Assert.Equal("partial", (await Call(d, "status")).Payload["link"]!.GetValue<string>());
        var back = (await Call(d, "connect", new JsonObject { ["dongle"] = "d2" })).Payload;
        Assert.Equal("connected", back["link"]!.GetValue<string>());
    }

    /// <summary>
    /// save_pcap's dongle argument is the filter key; naming it twice is an error.
    /// </summary>
    [Fact]
    public async Task SavePcapDongleArgument()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        var d = Dispatcher(rig);
        await Call(d, "configure", new JsonObject { ["mode"] = "ble", ["start"] = true });
        rig.Set.Dongles[0].EmitBle(10, 37, -50, 1, 0, Lines.AdvIndTest);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 1));
        var saved = (await Call(d, "save_pcap", new JsonObject { ["name"] = "x", ["dongle"] = "d1", ["format"] = "pcap" })).Payload;
        Assert.Equal(1, saved["frames"]!.GetValue<int>());
        var (_, isError) = await Call(d, "save_pcap", new JsonObject { ["name"] = "y", ["dongle"] = "d1", ["filter"] = new JsonObject { ["dongle"] = "d1" } });
        Assert.True(isError);
    }
}
