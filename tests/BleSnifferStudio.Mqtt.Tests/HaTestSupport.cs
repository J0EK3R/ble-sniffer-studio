// Test support of the Home Assistant tests: a changeable status, a scriptable control and a rig around the publisher.

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Mqtt.HomeAssistant;
using BleSnifferStudio.TestSupport;

namespace BleSnifferStudio.Mqtt.Tests;

/// <summary>
/// An <see cref="IHaControl"/> that records its calls and can be told to fail or to hang.
/// </summary>
public sealed class FakeHaControl : IHaControl
{
    /// <summary>Calls in order, e.g. <c>start:</c>, <c>stop:d1</c>, <c>record_start:name</c>, <c>record_stop</c>.</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>When set, every call waits for it before it returns (a hanging engine call).</summary>
    public volatile TaskCompletionSource? Gate;

    /// <summary>When set, every call throws it.</summary>
    public volatile Exception? Failure;

    public Task StartAsync(string? dongle, CancellationToken ct) => Run($"start:{dongle}");

    public Task StopAsync(string? dongle, CancellationToken ct) => Run($"stop:{dongle}");

    public Task RecordStartAsync(string name, CancellationToken ct) => Run($"record_start:{name}");

    public Task RecordStopAsync(CancellationToken ct) => Run("record_stop");

    private async Task Run(string call)
    {
        Calls.Enqueue(call);
        if (Gate is { } gate)
        {
            await gate.Task; // deliberately ignores the cancellation token
        }

        if (Failure is { } failure)
        {
            throw failure;
        }
    }
}

/// <summary>
/// A publisher with a fake broker, a manual clock, a changeable status and a fake control.
/// </summary>
public sealed class HaRig : IAsyncDisposable
{
    private readonly object _lock = new();
    private readonly JsonObject _status;

    /// <summary>Fast timings: no waiting for republish delays and command spacing.</summary>
    public static readonly MqttPublisherOptions Fast = new()
    {
        ReconnectInitial = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(80), StatusCheck = TimeSpan.FromMilliseconds(20),
        FailLogInterval = TimeSpan.FromMilliseconds(50), HaCommandSpacing = TimeSpan.Zero, HaRepublishDelay = TimeSpan.Zero, HaRepublishJitter = TimeSpan.Zero,
        HaBirthGap = TimeSpan.FromSeconds(2), HaPublishTimeout = TimeSpan.FromSeconds(5), HaCommandTimeout = TimeSpan.FromSeconds(5),
    };

    private HaRig(MqttSettings settings, JsonObject status, MqttPublisherOptions options, string? dir)
    {
        Settings = settings;
        _status = status;
        Publisher = new MqttPublisher(settings, Snapshot, Factory, Clock, options, null, null, Control, dir);
    }

    public FakeFactory Factory { get; } = new();

    public ManualClock Clock { get; } = new();

    public FakeHaControl Control { get; } = new();

    public MqttSettings Settings { get; }

    public MqttPublisher Publisher { get; }

    /// <summary>Base topic of the rig.</summary>
    public string Base => $"{Settings.Prefix}/{Settings.Id}";

    /// <summary>State topic of the rig.</summary>
    public string StateTopic => $"{Base}/ha/state";

    /// <summary>Settings as the loader leaves them, with small changes by the test.</summary>
    public static MqttSettings DefaultSettings(Action<MqttSettings>? tweak = null)
    {
        var settings = new MqttSettings { Enabled = true, Id = "pc1", Prefix = "ble-sniffer", Host = "fake", Port = 1883, ClientId = "c", HaStateIntervalS = 10 };
        tweak?.Invoke(settings);
        return settings;
    }

    /// <summary>Creates the rig (not started).</summary>
    public static HaRig Create(Action<MqttSettings>? tweak = null, string[]? dongles = null, MqttPublisherOptions? options = null, string? dir = null) =>
        new(DefaultSettings(tweak), StatusOf(dongles), options ?? Fast, dir);

    /// <summary>Starts the publisher and waits until it is announced and the first state is out.</summary>
    public async Task<HaRig> StartAsync()
    {
        Publisher.Start();
        if (!await Polling.UntilAsync(() => Publisher.Connected && (!Settings.HaDiscovery || StateCount > 0 || Settings.HaControl)))
        {
            throw new TimeoutException("the publisher did not connect");
        }

        return this;
    }

    /// <summary>Changes the status (the next status check sees it).</summary>
    public void Change(Action<JsonObject> change)
    {
        lock (_lock)
        {
            change(_status);
        }
    }

    private JsonObject Snapshot()
    {
        lock (_lock)
        {
            return (JsonObject)_status.DeepClone();
        }
    }

    /// <summary>Messages published to a topic so far.</summary>
    public List<Published> To(string topic) => [.. Factory.Messages.Where(m => m.Topic == topic)];

    /// <summary>The device config topic of the rig.</summary>
    public string ConfigTopic => $"{Settings.HaDiscoveryPrefix}/device/{HaIdentity.NodeIdOf(Settings.Prefix, Settings.Id)}/config";

    /// <summary>The state published last, parsed.</summary>
    public JsonObject? LastState() => Factory.Messages.LastOrDefault(m => m.Topic == StateTopic) is { } m ? JsonNode.Parse(m.Payload)!.AsObject() : null;

    /// <summary>Number of state messages so far.</summary>
    public int StateCount => Factory.Messages.Count(m => m.Topic == StateTopic);

    /// <summary>Sends a message to the publisher as the broker would.</summary>
    public void Receive(string topic, string payload, bool retain = false) => Factory.Current!.Receive(topic, payload, retain);

    /// <summary>Single dongle status (no dongles) or a status that lists the given dongles.</summary>
    public static JsonObject StatusOf(string[]? dongles = null)
    {
        var status = new JsonObject
        {
            ["fw"] = "2.1.0", ["link"] = "connected", ["mode"] = "ble", ["running"] = true, ["port"] = "SIM0",
            ["follow"] = new JsonObject { ["addr"] = null, ["connected"] = false }, ["recording"] = null,
            ["buffer"] = new JsonObject { ["last_seq"] = 1 }, ["counters"] = new JsonObject { ["rx_rate_per_s"] = 5, ["crc_bad"] = 1 },
        };
        if (dongles is not null)
        {
            status["dongles"] = new JsonArray(dongles.Select(id => (JsonNode)new JsonObject
            {
                ["id"] = id, ["label"] = "", ["enabled"] = true, ["port"] = "COM-" + id, ["serial"] = "S-" + id, ["link"] = "connected", ["fw"] = "2.1.0",
                ["mode"] = "ble", ["running"] = true, ["follow"] = new JsonObject { ["addr"] = null, ["connected"] = false },
                ["counters"] = new JsonObject { ["rx_rate_per_s"] = 3, ["crc_bad"] = 0, ["duplicates"] = 0, ["reconnects"] = 0 },
            }).ToArray());
        }

        return status;
    }

    public async ValueTask DisposeAsync() => await Publisher.DisposeAsync();
}
