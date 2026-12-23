// Publisher logic against the in-memory connection.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public class PublisherTests
{
    private static readonly MqttPublisherOptions Fast = new()
    {
        ReconnectInitial = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(80),
        StatusCheck = TimeSpan.FromMilliseconds(20), FailLogInterval = TimeSpan.FromMilliseconds(50),
    };

    private static MqttSettings Settings(Action<MqttSettings>? tweak = null)
    {
        var s = new MqttSettings { Enabled = true, Id = "testpc", Prefix = "ble-sniffer", Host = "fake", Port = 1883, ClientId = "c" };
        tweak?.Invoke(s);
        return s;
    }

    private static JsonObject EngineStatus(string link = "connected", long lastSeq = 5)
    {
        var status = JsonNode.Parse(
            "{\"fw\":\"2.1.0\",\"link\":\"connected\",\"mode\":\"ble\",\"running\":true,\"port\":\"SIM0\"," +
            "\"follow\":{\"addr\":null,\"connected\":false},\"buffer\":{\"last_seq\":5,\"count\":5},\"counters\":{\"frames\":5}}")!.AsObject();
        status["link"] = link;
        status["buffer"]!["last_seq"] = lastSeq;
        return status;
    }

    private static Frame AdvFrame(string adv = "11:22:33:44:55:66", byte[]? pdu = null) => new()
    {
        Kind = FrameKinds.Ble, TsUs = 1_700_000_000_000_000, DevUs = 1000, Channel = 37, Rssi = -50, CrcOk = true,
        Pdu = pdu ?? [1, 2, 3], Data = [1, 2, 3],
        Decoded = new FieldBag { ["pdu"] = "ADV_IND", ["adv"] = adv, ["tx"] = 1, ["aa"] = "8E89BED6" },
    };

    private static async Task<(MqttPublisher Publisher, FakeFactory Factory, ManualClock Clock)> StartAsync(Action<MqttSettings>? tweak = null,
        Func<JsonObject>? status = null)
    {
        var factory = new FakeFactory();
        var clock = new ManualClock();
        var publisher = new MqttPublisher(Settings(tweak), status ?? (() => EngineStatus()), factory, clock, Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        return (publisher, factory, clock);
    }

    [Fact]
    public async Task AnnouncesOnlineAndRetainedStatus()
    {
        var (publisher, factory, _) = await StartAsync();
        await using (publisher)
        {
            var messages = factory.Snapshot();
            Assert.Contains(messages, m => m.Topic == "ble-sniffer/testpc/availability" && m.Payload == "online" && m.Qos == 1 && m.Retain);
            var status = Assert.Single(messages, m => m.Topic == "ble-sniffer/testpc/status");
            Assert.True(status.Retain);
            var parsed = JsonNode.Parse(status.Payload)!;
            Assert.True(parsed["online"]!.GetValue<bool>());
            Assert.Equal("SIM0", parsed["port"]!.GetValue<string>());
            Assert.NotNull(parsed["ts"]);
            Assert.Equal("ble-sniffer/testpc/availability", factory.Current!.WillTopic);
        }
    }

    [Fact]
    public async Task ClientSetupErrorIsCountedRetriedAndNeverBreaksShutdown()
    {
        var factory = new FakeFactory { FailCreate = true };
        var publisher = new MqttPublisher(Settings(), () => EngineStatus(), factory, new ManualClock(), Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => publisher.Status()["connect_failures"]!.Num() >= 2));
        Assert.Contains("cannot read the CA file", publisher.Status()["last_error"]!.GetValue<string>());
        factory.FailCreate = false; // the problem is fixed: the loop is still alive and connects
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        await publisher.DisposeAsync();

        var broken = new FakeFactory { FailCreate = true };
        var again = new MqttPublisher(Settings(), () => EngineStatus(), broken, new ManualClock(), Fast);
        again.Start();
        Assert.True(await Polling.UntilAsync(() => again.Status()["connect_failures"]!.Num() >= 1));
        await again.DisposeAsync(); // must not throw
    }

    [Fact]
    public async Task OrderlyStopPublishesOffline()
    {
        var (publisher, factory, _) = await StartAsync();
        await publisher.DisposeAsync();
        Assert.Contains(factory.Snapshot(), m => m.Topic.EndsWith("/availability") && m.Payload == "offline" && m.Retain);
    }

    [Fact]
    public async Task FramesGoToPerDeviceTopics()
    {
        var (publisher, factory, _) = await StartAsync();
        await using (publisher)
        {
            publisher.Offer(AdvFrame());
            Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Any(m => m.Topic == "ble-sniffer/testpc/frames/ble/112233445566")));
            var message = factory.Snapshot().First(m => m.Topic.EndsWith("112233445566"));
            Assert.Equal(0, message.Qos);
            Assert.False(message.Retain);
            Assert.Equal("ADV_IND", JsonNode.Parse(message.Payload)!["pdu"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task FramesOfferedWhileTheSessionIsBeingAnnouncedAreNotLost()
    {
        // A client that waits for the retained "online" message starts sending at once; the status publish may still be running.
        var factory = new FakeFactory { StatusGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var publisher = new MqttPublisher(Settings(), () => EngineStatus(), factory, new ManualClock(), Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Any(m => m.Payload == "online")));
        Assert.False(publisher.Connected); // not announced yet
        publisher.Offer(AdvFrame());
        factory.StatusGate.SetResult();
        Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Any(m => m.Topic == "ble-sniffer/testpc/frames/ble/112233445566")));
        Assert.Equal(0, publisher.Status()["dropped"]!.Num());
    }

    [Fact]
    public async Task FramesQueuedDuringAFailedAnnouncementAreCountedAndTheLoopGoesOn()
    {
        var factory = new FakeFactory { StatusGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var publisher = new MqttPublisher(Settings(), () => EngineStatus(), factory, new ManualClock(), Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Any(m => m.Payload == "online")));
        publisher.Offer(AdvFrame());
        factory.StatusGate.SetException(new IOException("link broke")); // the announcement fails: the session ends
        Assert.True(await Polling.UntilAsync(() => publisher.Status()["dropped"]!.Num() == 1)); // counted, the pump is not stuck
        factory.StatusGate = null;
        Assert.True(await Polling.UntilAsync(() => publisher.Connected)); // reconnected
    }

    [Fact]
    public async Task MarkersAndEventsBypassFilterAndLimits()
    {
        var (publisher, factory, _) = await StartAsync(s =>
        {
            s.Filter = new JsonObject { ["kind"] = "xn" }; // would suppress every BLE frame
            s.MaxPerTopicPerS = 1;
            s.MaxTotalPerS = 1;
        });
        await using (publisher)
        {
            for (var i = 0; i < 5; i++)
            {
                publisher.Offer(new Frame { Kind = FrameKinds.Mark, TsUs = 1_700_000_000_000_000, Label = "m" + i });
            }

            publisher.Offer(new Frame { Kind = FrameKinds.Conn, TsUs = 1_700_000_000_000_000, Info = new FieldBag { ["ev"] = "connect" } });
            Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Count(m => m.Topic.EndsWith("/marker")) == 5
                && factory.Snapshot().Any(m => m.Topic.EndsWith("/event"))));
            Assert.All(factory.Snapshot().Where(m => m.Topic.EndsWith("/marker") || m.Topic.EndsWith("/event")), m => Assert.Equal(1, m.Qos));
        }
    }

    [Fact]
    public async Task FilterDedupeAndRateLimitSuppress()
    {
        var (publisher, _, clock) = await StartAsync(s =>
        {
            s.MaxPerTopicPerS = 2;
            s.AdvDedupeMs = 1000;
        });
        await using (publisher)
        {
            // identical bytes: only the first passes inside the window
            publisher.Offer(AdvFrame());
            publisher.Offer(AdvFrame());
            Assert.True(await Polling.UntilAsync(() => publisher.Status()["suppressed"]!.Num() == 1));
            // different bytes of the same advertiser: bucket allows 2 per second (one used) -> one more, the third is limited
            publisher.Offer(AdvFrame(pdu: [9]));
            publisher.Offer(AdvFrame(pdu: [8]));
            Assert.True(await Polling.UntilAsync(() => publisher.Status()["suppressed"]!.Num() == 2));
            Assert.Equal(2, publisher.Status()["published"]!.Num());
            // after the window the identical frame is published again
            clock.Advance(TimeSpan.FromSeconds(2));
            publisher.Offer(AdvFrame());
            Assert.True(await Polling.UntilAsync(() => publisher.Status()["published"]!.Num() == 3));
        }
    }

    [Fact]
    public async Task FrameOfOtherAdvertiserIsFilteredByConfiguredFilter()
    {
        var (publisher, factory, _) = await StartAsync(s => s.Filter = new JsonObject { ["mac"] = "AA:BB:CC:DD:EE:FF" });
        await using (publisher)
        {
            publisher.Offer(AdvFrame());
            Assert.True(await Polling.UntilAsync(() => publisher.Status()["suppressed"]!.Num() == 1));
            Assert.DoesNotContain(factory.Snapshot(), m => m.Topic.Contains("/frames/"));
        }
    }

    [Fact]
    public async Task OfferWhileDisconnectedCountsDrop()
    {
        var factory = new FakeFactory { RefuseNext = int.MaxValue };
        var publisher = new MqttPublisher(Settings(), () => EngineStatus(), factory, new ManualClock(), Fast);
        publisher.Start();
        await using (publisher)
        {
            publisher.Offer(AdvFrame());
            Assert.Equal(1, publisher.Status()["dropped"]!.Num());
            Assert.True(await Polling.UntilAsync(() => publisher.Status()["connect_failures"]!.Num() >= 2));
            Assert.Equal("cannot connect to fake:1883", publisher.Status()["last_error"]!.GetValue<string>());
            Assert.False(publisher.Status()["connected"]!.GetValue<bool>());
        }
    }

    [Fact]
    public async Task ReconnectsAfterFailuresAndClearsError()
    {
        var factory = new FakeFactory { RefuseNext = 3 };
        var publisher = new MqttPublisher(Settings(), () => EngineStatus(), factory, new ManualClock(), Fast);
        publisher.Start();
        await using (publisher)
        {
            Assert.True(await Polling.UntilAsync(() => publisher.Connected));
            Assert.Equal(4, factory.Attempts);
            Assert.Equal(0, publisher.Status()["connect_failures"]!.Num());
            Assert.Null(publisher.Status()["last_error"]);
        }
    }

    [Fact]
    public async Task LostConnectionIsReestablishedAndStatusRepublished()
    {
        var (publisher, factory, _) = await StartAsync();
        await using (publisher)
        {
            var first = factory.Current!;
            first.Drop("broker went away");
            Assert.True(await Polling.UntilAsync(() => factory.Current != first && publisher.Connected));
            Assert.Equal(2, factory.Snapshot().Count(m => m.Topic.EndsWith("/status")));
            Assert.Equal(2, factory.Snapshot().Count(m => m.Topic.EndsWith("/availability") && m.Payload == "online"));
        }
    }

    [Fact]
    public async Task StatusIsRepublishedWhenLinkChanges()
    {
        var link = "connected";
        var (publisher, factory, _) = await StartAsync(status: () => EngineStatus(link));
        await using (publisher)
        {
            link = "down";
            Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Any(m => m.Topic.EndsWith("/status") && m.Payload.Contains("\"link\":\"down\""))));
        }
    }

    [Fact]
    public async Task StalledBrokerNeverBlocksOfferAndCountsDrops()
    {
        var (publisher, factory, _) = await StartAsync(s =>
        {
            s.QueueSize = 100;
            s.AdvDedupeMs = 0;
            s.MaxPerTopicPerS = 1_000_000;
            s.MaxTotalPerS = 1_000_000;
        });
        await using (publisher)
        {
            factory.Stalled = true;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 100_000; i++)
            {
                publisher.Offer(AdvFrame());
            }

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"offering 100000 frames took {watch.Elapsed}");
            Assert.True(publisher.Status()["dropped"]!.Num() >= 99_000);
        }
    }

    [Fact]
    public void TokenBucketRefillsOverTime()
    {
        var clock = new ManualClock();
        var bucket = new TokenBucket(2, 2, clock);
        Assert.True(bucket.Allow());
        Assert.True(bucket.Allow());
        Assert.False(bucket.Allow());
        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.True(bucket.Allow());
        Assert.False(bucket.Allow());
    }

    [Fact]
    public void LruTableEvictsOldest()
    {
        var table = new LruTable<int>(2);
        table.Set("a", 1);
        table.Set("b", 2);
        Assert.True(table.TryGet("a", out _)); // a is now the most recent
        table.Set("c", 3);
        Assert.False(table.TryGet("b", out _));
        Assert.True(table.TryGet("a", out _));
        Assert.Equal(2, table.Count);
    }
}

/// <summary>
/// The opt-in decoded topics.
/// </summary>
public class DecodedTopicTests
{
    // generous rate limits: the manual clock never refills a bucket
    private static MqttSettings Settings() => new()
    {
        Enabled = true, Id = "testpc", Prefix = "ble-sniffer", Host = "fake", Port = 1883, ClientId = "c", MaxPerTopicPerS = 1000, MaxTotalPerS = 10000,
    };

    private static JsonObject Status() => JsonNode.Parse("{\"fw\":\"2.1.0\",\"link\":\"connected\",\"buffer\":{\"last_seq\":5,\"count\":5}}")!.AsObject();

    // Publishes the simulated GATT session, with or without the decoded topics; returns everything that went out.
    private static async Task<List<Published>> RunAsync(bool decoded)
    {
        var rig = new AnalyzerRig();
        foreach (var line in BleSnifferStudio.Simulation.ConnectionScenario.Build(new BleSnifferStudio.Simulation.ConnectionScenarioOptions(), 1_000_000))
        {
            rig.Feed(line.Line);
        }

        var factory = new FakeFactory();
        var publisher = new MqttPublisher(Settings(), Status, factory, new ManualClock(),
            new MqttPublisherOptions { StatusCheck = TimeSpan.FromMilliseconds(20) }, null, decoded ? rig.Service : null);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        var sent = 0; // frames offered
        foreach (var frame in rig.Frames.Where(f => f.Kind == FrameKinds.Ble))
        {
            publisher.Offer(frame);
            sent++;
        }

        Assert.True(await Polling.UntilAsync(() => publisher.Status()["published"]!.Num() + publisher.Status()["suppressed"]!.Num() >= 1));
        await Task.Delay(300);
        await publisher.DisposeAsync();
        return factory.Snapshot().ToList();
    }

    [Fact]
    public async Task OffByDefaultExistingTopicsStayTheSame()
    {
        var without = await RunAsync(false);
        var with = await RunAsync(true);
        Assert.DoesNotContain(without, m => m.Topic.Contains("/decoded/"));
        Assert.Contains(with, m => m.Topic.Contains("/decoded/ble/conn/"));
        // everything the publisher sent before is still sent, byte for byte
        var plain = without.Where(m => m.Topic.Contains("/frames/")).Select(m => (m.Topic, m.Payload)).ToList();
        var kept = with.Where(m => m.Topic.Contains("/frames/")).Select(m => (m.Topic, m.Payload)).ToList();
        Assert.Equal(plain, kept);
    }

    [Fact]
    public async Task DecodedPayloadsAreSmallAndCarryTheAttFacts()
    {
        var with = await RunAsync(true);
        var decoded = with.Where(m => m.Topic.Contains("/decoded/")).ToList();
        Assert.NotEmpty(decoded);
        Assert.All(decoded, m => Assert.True(m.Payload.Length < 800, m.Payload.Length.ToString()));
        Assert.All(decoded, m => Assert.Equal(0, m.Qos));
        var notification = decoded.Select(m => JsonNode.Parse(m.Payload)!).First(j => j["att"]?["op"]?.GetValue<long>() == 0x1B);
        Assert.Equal(0x0E, notification["att"]!["handle"]!.GetValue<long>());
        Assert.Contains("Notification", notification["summary"]!.GetValue<string>());
    }

    /// <summary>
    /// A shutdown while the session is announced ("online" is out, the status publish still waits) must still publish "offline",
    /// disconnect and dispose the client once; otherwise the retained "online" stays and the connection leaks.
    /// </summary>
    [Fact]
    public async Task ShutdownDuringTheAnnouncementPublishesOfflineAndDisposesTheClient()
    {
        var factory = new FakeFactory { StatusGate = new TaskCompletionSource() };
        var publisher = new MqttPublisher(new MqttSettings { Enabled = true, Id = "testpc", Prefix = "ble-sniffer", Host = "fake", Port = 1883, ClientId = "c", HaDiscovery = false },
            () => HaRig.StatusOf(), factory, new ManualClock(), HaRig.Fast);
        publisher.Start();
        Assert.True(await Polling.UntilAsync(() => factory.Snapshot().Any(m => m is { Topic: "ble-sniffer/testpc/availability", Payload: "online" })));
        Assert.False(publisher.Connected); // still being announced: the status publish is held
        await publisher.DisposeAsync();
        Assert.Contains(factory.Snapshot(), m => m is { Topic: "ble-sniffer/testpc/availability", Payload: "offline", Retain: true });
        Assert.Equal((1, 1), (factory.Disconnects, factory.Disposals));
    }
}
