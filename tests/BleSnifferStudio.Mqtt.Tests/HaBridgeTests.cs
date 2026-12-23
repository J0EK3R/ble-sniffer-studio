// The Home Assistant bridge inside the publisher, against the fake connection: announce, subscriptions, commands,
// republish, removal, slow broker.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Model;
using BleSnifferStudio.Mqtt.HomeAssistant;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public sealed class HaBridgeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-ha-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static bool IsSet(string topic) => topic.EndsWith("/set", StringComparison.Ordinal);

    /// <summary>
    /// Order of the announcement: discovery, online, status, state; the config is retained QoS 1.
    /// </summary>
    [Fact]
    public async Task AnnounceOrder()
    {
        await using var rig = await HaRig.Create().StartAsync();
        var topics = rig.Factory.Snapshot().Select(m => m.Topic).ToList();
        var config = topics.IndexOf(rig.ConfigTopic);
        Assert.Equal(0, config);
        Assert.True(config < topics.IndexOf("ble-sniffer/pc1/availability"));
        Assert.True(topics.IndexOf("ble-sniffer/pc1/availability") < topics.IndexOf("ble-sniffer/pc1/status"));
        Assert.True(topics.IndexOf("ble-sniffer/pc1/status") < topics.IndexOf(rig.StateTopic));
        Assert.All(rig.Factory.Snapshot().Where(m => m.Topic is var t && (t == rig.ConfigTopic || t == rig.StateTopic)), m => Assert.Equal((1, true), (m.Qos, m.Retain)));
        Assert.Equal("homeassistant/device/ble_sniffer_pc1/config", rig.ConfigTopic);
    }

    /// <summary>
    /// With discovery and control off nothing of Home Assistant is published or subscribed.
    /// </summary>
    [Fact]
    public async Task EverythingOffIsSilent()
    {
        await using var rig = await HaRig.Create(s => s.HaDiscovery = false).StartAsync();
        Assert.DoesNotContain(rig.Factory.Snapshot(), m => m.Topic.Contains("/device/") || m.Topic.Contains("/ha/"));
        Assert.Empty(rig.Factory.Subscriptions);
    }

    /// <summary>
    /// Control off (the default): only the birth topic is subscribed, no .../set at all, and a command that arrives anyway does nothing.
    /// </summary>
    [Fact]
    public async Task ControlOffSubscribesNoCommandTopic()
    {
        await using var rig = await HaRig.Create().StartAsync();
        Assert.Equal(["homeassistant/status"], rig.Factory.Subscriptions);
        Assert.DoesNotContain(rig.Factory.Subscriptions, IsSet);
        rig.Receive("ble-sniffer/pc1/ha/capture/set", "ON");
        rig.Receive("ble-sniffer/pc1/ha/record/set", "ON");
        await Task.Delay(100);
        Assert.Empty(rig.Control.Calls);
        Assert.Equal(0, rig.Publisher.Status()["ha"]!["commands"]!.GetValue<long>());
    }

    /// <summary>
    /// Control on: the three command topics (and one per dongle with several dongles) are subscribed after the announcement.
    /// </summary>
    [Fact]
    public async Task ControlOnSubscribesTheCommandTopics()
    {
        await using var single = await HaRig.Create(s => s.HaControl = true).StartAsync();
        Assert.Equal(["homeassistant/status", "ble-sniffer/pc1/ha/capture/set", "ble-sniffer/pc1/ha/record/set", "ble-sniffer/pc1/ha/record_name/set"], single.Factory.Subscriptions);
        await using var multi = await HaRig.Create(s => s.HaControl = true, ["d1", "d2"]).StartAsync();
        Assert.Equal(6, multi.Factory.Subscriptions.Count);
        Assert.Contains("ble-sniffer/pc1/ha/d2/capture/set", multi.Factory.Subscriptions);
    }

    /// <summary>
    /// Control on without discovery: commands work, but no discovery, birth subscription or state exists.
    /// </summary>
    [Fact]
    public async Task ControlWithoutDiscovery()
    {
        await using var rig = await HaRig.Create(s => (s.HaControl, s.HaDiscovery) = (true, false)).StartAsync();
        Assert.DoesNotContain("homeassistant/status", rig.Factory.Subscriptions);
        rig.Receive("ble-sniffer/pc1/ha/capture/set", "OFF");
        Assert.True(await Polling.UntilAsync(() => rig.Control.Calls.Count == 1));
        Assert.True(await Polling.UntilAsync(() => rig.To("ble-sniffer/pc1/ha/result").Count == 1));
        Assert.Equal(0, rig.StateCount);
    }

    /// <summary>
    /// Commands operate the control, each gets a result (not retained, QoS 0) and a state at once.
    /// </summary>
    [Fact]
    public async Task CommandsAreExecutedAndReported()
    {
        await using var rig = await HaRig.Create(s => s.HaControl = true, ["d1", "d2"]).StartAsync();
        var states = rig.StateCount;
        rig.Receive("ble-sniffer/pc1/ha/capture/set", "OFF");
        rig.Receive("ble-sniffer/pc1/ha/d2/capture/set", "ON");
        rig.Receive("ble-sniffer/pc1/ha/record/set", "OFF");
        Assert.True(await Polling.UntilAsync(() => rig.Control.Calls.Count == 3));
        Assert.Equal(["stop:", "start:d2", "record_stop"], rig.Control.Calls);
        Assert.True(await Polling.UntilAsync(() => rig.To("ble-sniffer/pc1/ha/result").Count == 3 && rig.StateCount >= states + 3));
        var results = rig.To("ble-sniffer/pc1/ha/result");
        Assert.All(results, r => Assert.Equal((0, false), (r.Qos, r.Retain)));
        Assert.Equal("""{"command":"capture","dongle":"d2","ok":true}""", results[1].Payload);
        Assert.Equal(3, rig.Publisher.Status()["ha"]!["commands"]!.GetValue<long>());
    }

    /// <summary>
    /// A typed recording name is used once; invalid names (paths) are rejected and never stored.
    /// </summary>
    [Fact]
    public async Task RecordingNameFlow()
    {
        await using var rig = await HaRig.Create(s => s.HaControl = true).StartAsync();
        foreach (var bad in new[] { "../x", "a/b", ".hidden", "C:\\x", new string('n', 65) })
        {
            rig.Receive("ble-sniffer/pc1/ha/record_name/set", bad);
        }

        rig.Receive("ble-sniffer/pc1/ha/record_name/set", "take-3");
        Assert.True(await Polling.UntilAsync(() => rig.LastState()?["recording_name"]?.GetValue<string>() == "take-3"));
        rig.Receive("ble-sniffer/pc1/ha/record/set", "ON");
        Assert.True(await Polling.UntilAsync(() => rig.Control.Calls.Count == 1));
        Assert.Equal(["record_start:take-3"], rig.Control.Calls);
        Assert.Equal(5, rig.Publisher.Status()["ha"]!["rejected"]!.GetValue<long>());
        Assert.True(await Polling.UntilAsync(() => rig.LastState()?["recording_name"]?.GetValue<string>() == ""));
    }

    /// <summary>
    /// Retained, malformed and oversize commands do nothing and are counted; a valid one after them still works.
    /// </summary>
    [Fact]
    public async Task BadCommandsAreIgnoredAndCounted()
    {
        await using var rig = await HaRig.Create(s => s.HaControl = true).StartAsync();
        var current = rig.Factory.Current!;
        current.Receive("ble-sniffer/pc1/ha/capture/set", "ON", retain: true);
        current.Receive("ble-sniffer/pc1/ha/capture/set", "on");
        current.Receive("ble-sniffer/pc1/ha/capture/set", " ON");
        current.ReceiveRaw("ble-sniffer/pc1/ha/capture/set", [], oversize: true);
        current.ReceiveRaw("ble-sniffer/pc1/ha/capture/set", [0xFF, 0xFE]);
        current.Receive("ble-sniffer/pc1/ha/capture/set", "OFF");
        Assert.True(await Polling.UntilAsync(() => rig.Control.Calls.Count == 1));
        Assert.Equal(["stop:"], rig.Control.Calls);
        Assert.Equal(5, rig.Publisher.Status()["ha"]!["rejected"]!.GetValue<long>());
    }

    /// <summary>
    /// A refusal of the engine is published as a result with its text, and a command that hangs only delays itself: the next one is executed after the timeout.
    /// </summary>
    [Fact]
    public async Task EngineErrorAndHangingCallDoNotBlockTheQueue()
    {
        var options = new MqttPublisherOptions
        {
            ReconnectInitial = TimeSpan.FromMilliseconds(20), StatusCheck = TimeSpan.FromMilliseconds(20), HaCommandSpacing = TimeSpan.Zero,
            HaCommandTimeout = TimeSpan.FromMilliseconds(200),
        };
        await using var rig = await HaRig.Create(s => s.HaControl = true, options: options).StartAsync();
        rig.Control.Failure = new HaControlException("already recording to x.pcapng; stop it first");
        rig.Receive("ble-sniffer/pc1/ha/record/set", "ON");
        Assert.True(await Polling.UntilAsync(() => rig.To("ble-sniffer/pc1/ha/result").Count == 1));
        Assert.Contains("already recording", rig.To("ble-sniffer/pc1/ha/result")[0].Payload);

        rig.Control.Failure = null;
        rig.Control.Gate = new TaskCompletionSource(); // the engine hangs
        rig.Receive("ble-sniffer/pc1/ha/capture/set", "ON");
        rig.Receive("ble-sniffer/pc1/ha/capture/set", "OFF");
        Assert.True(await Polling.UntilAsync(() => rig.To("ble-sniffer/pc1/ha/result").Count == 3));
        Assert.Contains("timed out", rig.To("ble-sniffer/pc1/ha/result")[1].Payload);
        Assert.Equal(3, rig.Control.Calls.Count);
        rig.Control.Gate.SetResult();
    }

    /// <summary>
    /// A flood of commands while the engine hangs fills the bounded queue; the rest is dropped and counted, nothing throws or blocks the caller.
    /// </summary>
    [Fact]
    public async Task CommandQueueOverflowIsDropped()
    {
        var options = new MqttPublisherOptions { ReconnectInitial = TimeSpan.FromMilliseconds(20), StatusCheck = TimeSpan.FromMilliseconds(20), HaCommandTimeout = TimeSpan.FromSeconds(30) };
        await using var rig = await HaRig.Create(s => s.HaControl = true, options: options).StartAsync();
        rig.Control.Gate = new TaskCompletionSource();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 100; i++)
        {
            rig.Receive("ble-sniffer/pc1/ha/capture/set", "ON");
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10)); // generous: only a blocking caller would fail
        Assert.InRange(rig.Publisher.Status()["ha"]!["dropped"]!.GetValue<long>(), 85, 99);
        rig.Control.Gate.SetResult();
    }

    /// <summary>
    /// A live birth message republishes discovery and state; a retained "online", "offline" and a second birth inside the gap do not.
    /// </summary>
    [Fact]
    public async Task BirthMessageRepublishes()
    {
        await using var rig = await HaRig.Create().StartAsync();
        Assert.Single(rig.To(rig.ConfigTopic));
        rig.Receive("homeassistant/status", "online", retain: true);
        rig.Receive("homeassistant/status", "offline");
        await Task.Delay(150);
        Assert.Single(rig.To(rig.ConfigTopic));

        rig.Receive("homeassistant/status", "online");
        Assert.True(await Polling.UntilAsync(() => rig.To(rig.ConfigTopic).Count == 2 && rig.StateCount == 2));
        rig.Receive("homeassistant/status", "online"); // 0 s later on the manual clock: inside the gap
        await Task.Delay(150);
        Assert.Equal(2, rig.To(rig.ConfigTopic).Count);

        rig.Clock.Advance(TimeSpan.FromSeconds(3));
        rig.Receive("homeassistant/status", "online");
        Assert.True(await Polling.UntilAsync(() => rig.To(rig.ConfigTopic).Count == 3));
    }

    /// <summary>
    /// A refused birth subscription is only logged; the rest keeps working.
    /// </summary>
    [Fact]
    public async Task RefusedBirthSubscriptionIsNotFatal()
    {
        var rig = HaRig.Create();
        rig.Factory.RefuseSubscription = t => t == "homeassistant/status";
        await using var started = await rig.StartAsync();
        Assert.True(rig.Publisher.Connected);
        Assert.Single(rig.To(rig.ConfigTopic));
    }

    /// <summary>
    /// After a broker reconnect discovery, availability and state are published again and the subscriptions are set again.
    /// </summary>
    [Fact]
    public async Task ReconnectRepublishes()
    {
        await using var rig = await HaRig.Create(s => s.HaControl = true).StartAsync();
        rig.Factory.Current!.Drop("broker went away");
        Assert.True(await Polling.UntilAsync(() => rig.To(rig.ConfigTopic).Count == 2 && rig.StateCount == 2 && rig.Factory.Subscriptions.Count == 8));
        rig.Receive("ble-sniffer/pc1/ha/capture/set", "OFF"); // the new session executes commands
        Assert.True(await Polling.UntilAsync(() => rig.Control.Calls.Count == 1));
    }

    // The messages to a topic, payload only.
    private static List<string> Payloads(HaRig rig, string topic) => [.. rig.To(topic).Select(m => m.Payload)];

    /// <summary>
    /// Switching discovery off removes the device (empty retained message) and forgets it; nothing more is published for it.
    /// </summary>
    [Fact]
    public async Task DiscoveryOffRemovesTheDevice()
    {
        await using (var first = await HaRig.Create(dir: _dir).StartAsync())
        {
            Assert.True(File.Exists(Path.Combine(_dir, "ha-discovery.json")));
        }

        await using var off = await HaRig.Create(s => s.HaDiscovery = false, dir: _dir).StartAsync();
        var clears = off.To(off.ConfigTopic);
        Assert.Equal(("", true, 1), (clears.Single().Payload, clears.Single().Retain, clears.Single().Qos));
        Assert.False(File.Exists(Path.Combine(_dir, "ha-discovery.json")));
        Assert.Equal(0, off.StateCount);
    }

    /// <summary>
    /// Another id, topic prefix or discovery prefix removes the old device and publishes the new one.
    /// </summary>
    [Theory]
    [InlineData("id")]
    [InlineData("prefix")]
    [InlineData("discovery")]
    public async Task IdentityChangeRemovesTheOldDevice(string what)
    {
        await using (var first = await HaRig.Create(dir: _dir).StartAsync())
        {
        }

        await using var second = await HaRig.Create(s =>
        {
            if (what == "id") { s.Id = "pc2"; }
            if (what == "prefix") { s.Prefix = "lab"; }
            if (what == "discovery") { s.HaDiscoveryPrefix = "ha2"; }
        }, dir: _dir).StartAsync();
        var messages = second.Factory.Snapshot();
        Assert.Equal(("", true), (messages[0].Payload, messages[0].Retain)); // the old device first
        Assert.Equal("homeassistant/device/ble_sniffer_pc1/config", messages[0].Topic);
        Assert.NotEqual(messages[0].Topic, messages[1].Topic);
        Assert.StartsWith("{", messages[1].Payload);
    }

    /// <summary>
    /// Switching control on or off clears the device first and publishes the other entity set.
    /// </summary>
    [Fact]
    public async Task ControlChangeSwapsTheEntitySetViaClear()
    {
        await using (var first = await HaRig.Create(dir: _dir).StartAsync())
        {
        }

        await using var second = await HaRig.Create(s => s.HaControl = true, dir: _dir).StartAsync();
        var config = second.To(second.ConfigTopic);
        Assert.Equal(2, config.Count);
        Assert.Equal("", config[0].Payload);
        Assert.Contains("\"capture\"", config[1].Payload);
        Assert.DoesNotContain("\"capturing\"", config[1].Payload);
    }

    /// <summary>
    /// A changed dongle list swaps the entity set the same way; an unchanged setting only overwrites the document (no clear).
    /// </summary>
    [Fact]
    public async Task DongleListChangeClearsUnchangedDoesNot()
    {
        await using (var first = await HaRig.Create(dir: _dir, dongles: ["d1", "d2"]).StartAsync())
        {
        }

        await using (var same = await HaRig.Create(dir: _dir, dongles: ["d1", "d2"]).StartAsync())
        {
            Assert.DoesNotContain(same.To(same.ConfigTopic), m => m.Payload == "");
        }

        await using var changed = await HaRig.Create(dir: _dir, dongles: ["d1", "d2", "d3"]).StartAsync();
        Assert.Equal("", changed.To(changed.ConfigTopic)[0].Payload);
    }

    /// <summary>
    /// An application shutdown publishes offline but removes no entity.
    /// </summary>
    [Fact]
    public async Task ShutdownRemovesNothing()
    {
        var rig = HaRig.Create(dir: _dir);
        await rig.StartAsync();
        await rig.DisposeAsync();
        Assert.DoesNotContain(rig.Factory.Snapshot(), m => m.Payload == "" && m.Topic.EndsWith("/config", StringComparison.Ordinal));
        Assert.Contains(rig.Factory.Snapshot(), m => m is { Topic: "ble-sniffer/pc1/availability", Payload: "offline" });
        Assert.True(File.Exists(Path.Combine(_dir, "ha-discovery.json")));
    }

    /// <summary>
    /// A damaged state file is ignored and replaced.
    /// </summary>
    [Fact]
    public async Task DamagedStateFileIsIgnored()
    {
        File.WriteAllText(Path.Combine(_dir, "ha-discovery.json"), "{ not json");
        await using var rig = await HaRig.Create(dir: _dir).StartAsync();
        Assert.Single(rig.To(rig.ConfigTopic));
        Assert.Contains("ble_sniffer_pc1", File.ReadAllText(Path.Combine(_dir, "ha-discovery.json")));
    }

    /// <summary>
    /// The state follows the status: a link loss is published (after the gap) and the numbers only at the interval.
    /// </summary>
    [Fact]
    public async Task StateFollowsTheStatusSlowly()
    {
        await using var rig = await HaRig.Create().StartAsync();
        var before = rig.StateCount;
        rig.Change(s => s["counters"]!["rx_rate_per_s"] = 99);
        await Task.Delay(150);
        Assert.Equal(before, rig.StateCount); // the manual clock did not move: no message for a number
        rig.Clock.Advance(TimeSpan.FromSeconds(2));
        rig.Change(s => s["link"] = "disconnected");
        Assert.True(await Polling.UntilAsync(() => rig.LastState()?["connected"]?.GetValue<bool>() == false));
        Assert.Equal(5, rig.LastState()!["fps"]!.GetValue<int>());
        rig.Clock.Advance(TimeSpan.FromSeconds(11));
        Assert.True(await Polling.UntilAsync(() => rig.LastState()?["fps"]?.GetValue<int>() == 99));
    }

    private static MqttPublisherOptions Stalling(TimeSpan timeout) => new()
    {
        ReconnectInitial = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(40), StatusCheck = TimeSpan.FromMilliseconds(20),
        HaPublishTimeout = timeout,
    };

    /// <summary>
    /// A broker that swallows the discovery document does not keep the application offline: availability, status and frames
    /// go on, the state file is already written (so a later clean-up finds the device) and the next announce tries again.
    /// </summary>
    [Fact]
    public async Task FailingDiscoveryDoesNotBlockTheAnnouncement()
    {
        var rig = HaRig.Create(options: Stalling(TimeSpan.FromMilliseconds(200)), dir: _dir);
        rig.Factory.StallWhen = t => t.EndsWith("/device/ble_sniffer_pc1/config", StringComparison.Ordinal);
        rig.Publisher.Start();
        Assert.True(await Polling.UntilAsync(() => rig.Publisher.Connected));
        Assert.Contains(rig.Factory.Snapshot(), m => m is { Topic: "ble-sniffer/pc1/availability", Payload: "online" });
        Assert.Contains(rig.Factory.Snapshot(), m => m.Topic == "ble-sniffer/pc1/status");
        Assert.True(File.Exists(Path.Combine(_dir, "ha-discovery.json")));
        rig.Factory.StallWhen = null; // the broker recovers: the next announce publishes the document
        rig.Factory.Current!.Drop("test");
        Assert.True(await Polling.UntilAsync(() => rig.To(rig.ConfigTopic).Count == 1));
        await rig.DisposeAsync();
    }

    /// <summary>
    /// A connection that is lost while the announcement waits still ends the session (it reconnects), and the offering of frames never waits.
    /// </summary>
    [Fact]
    public async Task LostConnectionDuringDiscoveryEndsTheSession()
    {
        var rig = HaRig.Create(options: Stalling(TimeSpan.FromSeconds(60)));
        rig.Factory.StallWhen = t => t.EndsWith("/device/ble_sniffer_pc1/config", StringComparison.Ordinal);
        rig.Publisher.Start();
        var frame = new Frame { Kind = FrameKinds.Mark, TsUs = 1, Label = "x" };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 100_000; i++)
        {
            rig.Publisher.Offer(frame);
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"offering took {watch.Elapsed}");
        Assert.True(await Polling.UntilAsync(() => rig.Factory.Current is not null));
        rig.Factory.Current!.Drop("cable pulled");
        Assert.True(await Polling.UntilAsync(() => rig.Factory.Attempts >= 2));
        Assert.DoesNotContain(rig.Factory.Snapshot(), m => m.Payload == "online"); // never announced
        await rig.DisposeAsync();
    }

    /// <summary>
    /// A broker that accepts nothing on the state topic ends the session with a timeout (it reconnects).
    /// </summary>
    [Fact]
    public async Task StalledStateEndsTheSession()
    {
        var rig = HaRig.Create(options: Stalling(TimeSpan.FromMilliseconds(200)));
        rig.Factory.StallWhen = t => t.EndsWith("/ha/state", StringComparison.Ordinal);
        rig.Publisher.Start();
        Assert.True(await Polling.UntilAsync(() => rig.Factory.Attempts >= 3));
        await rig.DisposeAsync();
    }

    /// <summary>
    /// A hand-edited state file with a wildcard in the prefix or node id is ignored: no clear is attempted and the session works.
    /// </summary>
    [Theory]
    [InlineData("{\"discovery_prefix\":\"ha/#\",\"node_id\":\"x\"}")]
    [InlineData("{\"discovery_prefix\":\"homeassistant\",\"node_id\":\"a+b\"}")]
    [InlineData("{\"discovery_prefix\":\"\",\"node_id\":\"x\"}")]
    public async Task InvalidStateFileRecordIsIgnored(string content)
    {
        File.WriteAllText(Path.Combine(_dir, "ha-discovery.json"), content);
        await using var rig = await HaRig.Create(s => s.HaDiscovery = false, dir: _dir).StartAsync();
        Assert.DoesNotContain(rig.Factory.Snapshot(), m => m.Topic.Contains('#') || m.Topic.Contains('+'));
        Assert.True(rig.Publisher.Connected);
    }

    /// <summary>
    /// The status of the publisher reports the Home Assistant counters.
    /// </summary>
    [Fact]
    public async Task PublisherStatusHasHaCounters()
    {
        await using var rig = await HaRig.Create().StartAsync();
        var ha = rig.Publisher.Status()["ha"]!.AsObject();
        Assert.Equal((true, false), (ha["discovery"]!.GetValue<bool>(), ha["control"]!.GetValue<bool>()));
    }
}
