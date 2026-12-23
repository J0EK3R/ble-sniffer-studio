// Home Assistant integration against a real MQTT broker implementation in the test process: retained discovery and
// state, commands reaching the control, stale retained commands, subscriptions.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Mqtt.HomeAssistant;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public sealed class HaBrokerTests : IAsyncLifetime
{
    private readonly FakeHaControl _control = new();
    private readonly List<MqttPublisher> _publishers = [];
    private InProcessBroker _broker = null!;

    public async ValueTask InitializeAsync() => _broker = await InProcessBroker.StartAsync();

    public async ValueTask DisposeAsync()
    {
        foreach (var publisher in _publishers)
        {
            await publisher.DisposeAsync();
        }

        await _broker.DisposeAsync();
    }

    private MqttPublisher Start(bool control, bool discovery = true)
    {
        var settings = new MqttSettings
        {
            Enabled = true, Host = "127.0.0.1", Port = _broker.Port, Id = "it", Prefix = "bs", ClientId = "bs-ha-" + Guid.NewGuid().ToString("N")[..8],
            Keepalive = 30, HaControl = control, HaDiscovery = discovery,
        };
        var options = new MqttPublisherOptions { StatusCheck = TimeSpan.FromMilliseconds(50), HaCommandSpacing = TimeSpan.Zero };
        var publisher = new MqttPublisher(settings, () => HaRig.StatusOf(), new MqttNetConnectionFactory(settings), null, options, null, null, _control);
        _publishers.Add(publisher);
        publisher.Start();
        return publisher;
    }

    /// <summary>
    /// The broker holds the retained device document and state of the sniffer.
    /// </summary>
    [Fact]
    public async Task BrokerSeesRetainedDiscoveryAndState()
    {
        Start(control: false);
        Assert.True(await Polling.UntilAsync(() => _broker.Last("bs/it/ha/state") is not null));
        var config = _broker.Last("homeassistant/device/bs_it/config")!;
        Assert.True(config.Retain);
        var document = JsonNode.Parse(config.Payload)!;
        Assert.Equal("bs_it", document["dev"]!["ids"]![0]!.GetValue<string>());
        Assert.Equal(8, document["cmps"]!.AsObject().Count); // 6 sensors + the read-only pair; no frame level entity
        Assert.True(_broker.Last("bs/it/ha/state")!.Retain);
        Assert.Equal("ble", JsonNode.Parse(_broker.Last("bs/it/ha/state")!.Payload)!["mode"]!.GetValue<string>());
    }

    /// <summary>
    /// Without control the broker never sees a subscription to a command topic, and a command published anyway has no effect.
    /// </summary>
    [Fact]
    public async Task ControlOffNoCommandSubscription()
    {
        var publisher = Start(control: false);
        Assert.True(await Polling.UntilAsync(() => _broker.Subscriptions.Contains("homeassistant/status")));
        await _broker.InjectAsync("bs/it/ha/capture/set", "ON");
        await Task.Delay(200);
        Assert.DoesNotContain(_broker.Subscriptions, s => s.EndsWith("/set", StringComparison.Ordinal));
        Assert.Empty(_control.Calls);
        Assert.True(publisher.Connected);
    }

    /// <summary>
    /// With control on, ON and OFF published to the command topics reach the control.
    /// </summary>
    [Fact]
    public async Task CommandsReachTheControl()
    {
        Start(control: true);
        Assert.True(await Polling.UntilAsync(() => _broker.Subscriptions.Count(s => s.EndsWith("/set", StringComparison.Ordinal)) == 3));
        await _broker.InjectAsync("bs/it/ha/capture/set", "OFF");
        await _broker.InjectAsync("bs/it/ha/record/set", "ON");
        Assert.True(await Polling.UntilAsync(() => _control.Calls.Count == 2));
        Assert.Equal("stop:", _control.Calls.First());
        Assert.StartsWith("record_start:ha-", _control.Calls.Last());
        Assert.True(await Polling.UntilAsync(() => _broker.Messages.Count(m => m.Topic == "bs/it/ha/result") == 2));
        Assert.All(_broker.Messages.Where(m => m.Topic == "bs/it/ha/result"), m => Assert.False(m.Retain));
    }

    /// <summary>
    /// A command that was published retained BEFORE the application subscribed is delivered with the retain flag and must be ignored;
    /// a live command after it still works.
    /// </summary>
    [Fact]
    public async Task StaleRetainedCommandIsIgnored()
    {
        await _broker.InjectAsync("bs/it/ha/capture/set", "ON", retain: true);
        await _broker.InjectAsync("bs/it/ha/record/set", "ON", retain: true);
        var publisher = Start(control: true);
        Assert.True(await Polling.UntilAsync(() => publisher.Status()["ha"]!["rejected"]!.GetValue<long>() == 2));
        await _broker.InjectAsync("bs/it/ha/capture/set", "OFF");
        Assert.True(await Polling.UntilAsync(() => _control.Calls.Count == 1));
        Assert.Equal(["stop:"], _control.Calls);
    }

    /// <summary>
    /// Discovery off removes the device from the broker: the retained document is replaced by an empty one (the broker deletes it).
    /// </summary>
    [Fact]
    public async Task EmptyRetainedPayloadRemovesTheDevice()
    {
        var dir = Directory.CreateTempSubdirectory("bss-ha-broker-").FullName;
        try
        {
            var settings = new MqttSettings { Enabled = true, Host = "127.0.0.1", Port = _broker.Port, Id = "it", Prefix = "bs", ClientId = "bs-a-" + Guid.NewGuid().ToString("N")[..8], Keepalive = 30 };
            var first = new MqttPublisher(settings, () => HaRig.StatusOf(), new MqttNetConnectionFactory(settings), null, null, null, null, _control, dir);
            first.Start();
            Assert.True(await Polling.UntilAsync(() => _broker.Last("homeassistant/device/bs_it/config") is { Payload.Length: > 0 }));
            Assert.True(await Polling.UntilAsync(() => File.Exists(Path.Combine(dir, "ha-discovery.json")))); // written when the broker acknowledged
            await first.DisposeAsync();

            var off = new MqttSettings { Enabled = true, Host = "127.0.0.1", Port = _broker.Port, Id = "it", Prefix = "bs", ClientId = "bs-b-" + Guid.NewGuid().ToString("N")[..8], Keepalive = 30, HaDiscovery = false };
            var second = new MqttPublisher(off, () => HaRig.StatusOf(), new MqttNetConnectionFactory(off), null, null, null, null, _control, dir);
            _publishers.Add(second);
            second.Start();
            Assert.True(await Polling.UntilAsync(() => _broker.Last("homeassistant/device/bs_it/config") is { Payload.Length: 0, Retain: true }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
