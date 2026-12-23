// MQTT with several dongles: the dongle id in payloads, the retained state and availability per dongle, the status list.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public class MultiDongleTests
{
    private static readonly MqttPublisherOptions Fast = new()
    {
        ReconnectInitial = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(80),
        StatusCheck = TimeSpan.FromMilliseconds(20), FailLogInterval = TimeSpan.FromMilliseconds(50),
    };

    private static JsonObject Dongle(string id, string link, string mode = "ble") => new()
    {
        ["id"] = id, ["label"] = "", ["enabled"] = true, ["port"] = "COM-" + id, ["serial"] = "SER-" + id, ["link"] = link, ["fw"] = "2.1.0",
        ["mode"] = mode, ["running"] = true, ["follow"] = new JsonObject { ["addr"] = null, ["connected"] = false },
        ["counters"] = new JsonObject { ["rx_rate_per_s"] = 3, ["crc_bad"] = 1, ["duplicates"] = 2, ["reconnects"] = 0 },
    };

    private static JsonObject Status(JsonArray dongles, string link) => new()
    {
        ["fw"] = "2.1.0", ["link"] = link, ["mode"] = "ble", ["running"] = true, ["port"] = "COM-d1",
        ["follow"] = new JsonObject { ["addr"] = null, ["connected"] = false }, ["buffer"] = new JsonObject { ["last_seq"] = 5, ["count"] = 5 },
        ["counters"] = new JsonObject { ["frames"] = 5 }, ["dongles"] = dongles,
    };

    private static Frame Adv(string? dongle) => new()
    {
        Kind = FrameKinds.Ble, TsUs = 1_700_000_000_000_000, DevUs = 1000, Channel = 37, Rssi = -50, CrcOk = true, Pdu = [1, 2, 3], Data = [1, 2, 3],
        Decoded = new FieldBag { ["pdu"] = "ADV_IND", ["adv"] = "11:22:33:44:55:66", ["tx"] = 1, ["aa"] = "8E89BED6" }, Dongle = dongle,
    };

    private static MqttSettings Settings() => new() { Enabled = true, Id = "testpc", Prefix = "ble-sniffer", Host = "fake", Port = 1883, ClientId = "c" };

    /// <summary>
    /// Every dongle gets a retained state and an availability that follows its link; the retained status carries the list and the aggregate link.
    /// </summary>
    [Fact]
    public async Task PerDongleStateAvailabilityAndStatusList()
    {
        var current = new JsonArray(Dongle("d1", "connected"), Dongle("d2", "disconnected"));
        var factory = new FakeFactory();
        await using var publisher = new MqttPublisher(Settings(), () => Status((JsonArray)current.DeepClone(), "partial"), factory, new ManualClock(), Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));

        var messages = factory.Snapshot();
        Assert.Contains(messages, m => m is { Topic: "ble-sniffer/testpc/dongles/d1/availability", Payload: "online", Qos: 1, Retain: true });
        Assert.Contains(messages, m => m is { Topic: "ble-sniffer/testpc/dongles/d2/availability", Payload: "offline", Retain: true });
        var state = JsonNode.Parse(messages.Single(m => m.Topic == "ble-sniffer/testpc/dongles/d1/status").Payload)!;
        Assert.Equal(("connected", "COM-d1", "SER-d1", 2), (state["link"]!.GetValue<string>(), state["port"]!.GetValue<string>(), state["serial"]!.GetValue<string>(), state["duplicates"]!.GetValue<int>()));
        var status = JsonNode.Parse(messages.Single(m => m.Topic == "ble-sniffer/testpc/status").Payload)!;
        Assert.Equal("partial", status["link"]!.GetValue<string>());
        Assert.Equal(2, status["dongles"]!.AsArray().Count);

        current[1] = Dongle("d2", "connected"); // d2 comes back: its availability flips
        Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Any(m => m is { Topic: "ble-sniffer/testpc/dongles/d2/availability", Payload: "online" })));
    }

    /// <summary>
    /// A shutdown marks every dongle offline.
    /// </summary>
    [Fact]
    public async Task ShutdownPublishesOfflineForEveryDongle()
    {
        var factory = new FakeFactory();
        var publisher = new MqttPublisher(Settings(), () => Status([Dongle("d1", "connected"), Dongle("d2", "connected")], "connected"), factory, new ManualClock(), Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        await publisher.DisposeAsync();
        var offline = factory.Snapshot().Where(m => m.Payload == "offline").Select(m => m.Topic).ToList();
        Assert.Contains("ble-sniffer/testpc/dongles/d1/availability", offline);
        Assert.Contains("ble-sniffer/testpc/dongles/d2/availability", offline);
        Assert.Contains("ble-sniffer/testpc/availability", offline);
    }

    /// <summary>
    /// Frame payloads carry the dongle only when there is one: the single dongle payload is untouched.
    /// </summary>
    [Fact]
    public void FramePayloadsCarryTheDongle()
    {
        Assert.Equal("d2", JsonNode.Parse(MqttTopics.FramePayload(Adv("d2")))!["dongle"]!.GetValue<string>());
        Assert.False(JsonNode.Parse(MqttTopics.FramePayload(Adv(null)))!.AsObject().ContainsKey("dongle"));
        Assert.Equal("ble-sniffer/testpc/frames/ble/112233445566", MqttTopics.ForFrame("ble-sniffer/testpc", Adv("d2"))); // the topic layout is unchanged
    }

    /// <summary>
    /// A single dongle status has no dongle topics and no list.
    /// </summary>
    [Fact]
    public async Task SingleDongleStatusHasNoDongleTopics()
    {
        var factory = new FakeFactory();
        await using var publisher = new MqttPublisher(Settings(), () => Status([], "connected").Also(s => s.Remove("dongles")), factory, new ManualClock(), Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        Assert.DoesNotContain(factory.Snapshot(), m => m.Topic.Contains("/dongles/"));
        Assert.False(JsonNode.Parse(factory.Snapshot().Single(m => m.Topic.EndsWith("/status", StringComparison.Ordinal)).Payload)!.AsObject().ContainsKey("dongles"));
    }
}

internal static class JsonObjectExtensions
{
    // Applies an action and returns the object (keeps the test lambdas short).
    public static JsonObject Also(this JsonObject json, Action<JsonObject> action)
    {
        action(json);
        return json;
    }
}
