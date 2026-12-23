// Home Assistant in the running application: the settings page switches discovery and control live, and a command from
// Home Assistant operates the (simulated) dongle and the recorder. Uses an MQTT broker inside the test process.

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public sealed class HomeAssistantHostTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<(string Topic, string Payload, bool Retain)> _seen = new();
    private readonly ConcurrentQueue<string> _subscribed = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-hahost-").FullName;
    private MqttServer _broker = null!;
    private int _port;

    public async ValueTask InitializeAsync()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _broker = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointPort(_port).Build());
        _broker.InterceptingPublishAsync += e =>
        {
            _seen.Enqueue((e.ApplicationMessage.Topic, Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray()), e.ApplicationMessage.Retain));
            return Task.CompletedTask;
        };
        _broker.ClientSubscribedTopicAsync += e =>
        {
            _subscribed.Enqueue(e.TopicFilter.Topic);
            return Task.CompletedTask;
        };
        await _broker.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _broker.StopAsync();
        _broker.Dispose();
        Directory.Delete(_dir, true);
    }

    private static Dictionary<string, string> Values(params (string Id, string Value)[] pairs) => pairs.ToDictionary(p => p.Id, p => p.Value);

    private static string Config(string node) => $"homeassistant/device/{node}/config";

    private (string Topic, string Payload, bool Retain)? Last(string topic) => _seen.Where(m => m.Topic == topic).Select(m => ((string, string, bool)?)m).LastOrDefault();

    private Task Publish(string topic, string payload) => _broker.InjectApplicationMessage(new InjectedMqttApplicationMessage(
        new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build()));

    private Task<HostRig> StartRig() => HostRig.StartAsync(web: true, tweak: s =>
    {
        s.DataDir = _dir;
        s.Mqtt = SettingsLoader.Build([], null, _dir).Mqtt;
        s.Sniffer.RecordDir = Path.Combine(_dir, "rec");
    });

    /// <summary>
    /// Discovery appears with MQTT, control swaps the entity set, discovery off and a new id remove the old device, all
    /// without a restart.
    /// </summary>
    [Fact]
    public async Task SettingsPageSwitchesDiscoveryAndControlLive()
    {
        await using var rig = await StartRig();
        var service = rig.App.Container.Resolve<ISettingsAccess>();
        var enable = Values(("mqtt.enabled", "true"), ("mqtt.host", "127.0.0.1"), ("mqtt.port", _port.ToString()), ("mqtt.prefix", "bs"), ("mqtt.id", "one"));
        Assert.True((await service.SaveAsync(enable, false)).Ok);
        Assert.True(await Polling.UntilAsync(() => Last(Config("bs_one"))?.Payload.Contains("\"capturing\"") == true));
        Assert.True(Last(Config("bs_one"))!.Value.Retain);
        Assert.True(await Polling.UntilAsync(() => Last("bs/one/ha/state") is not null));

        // control on: the other entity set (cleared first), command topics subscribed
        Assert.True((await service.SaveAsync(Values(("mqtt.ha_control", "true")), false)).Ok);
        Assert.True(await Polling.UntilAsync(() => Last(Config("bs_one"))?.Payload.Contains("\"capture\"") == true));
        Assert.Contains(_seen, m => m.Topic == Config("bs_one") && m.Payload == "");

        // discovery off: the device is removed
        Assert.True((await service.SaveAsync(Values(("mqtt.ha_discovery", "false")), false)).Ok);
        Assert.True(await Polling.UntilAsync(() => Last(Config("bs_one"))?.Payload == ""));
        Assert.True(await Polling.UntilAsync(() => !File.Exists(Path.Combine(_dir, "ha-discovery.json"))));

        // back on with another id: only the new device exists
        Assert.True((await service.SaveAsync(Values(("mqtt.ha_discovery", "true"), ("mqtt.id", "two")), false)).Ok);
        Assert.True(await Polling.UntilAsync(() => Last(Config("bs_two"))?.Payload.Contains("\"capture\"") == true));
        Assert.True(await Polling.UntilAsync(() => Last("bs/two/ha/state") is not null));
        var third = await service.SaveAsync(Values(("mqtt.id", "three")), false);
        Assert.True(third.Ok);
        Assert.True(await Polling.UntilAsync(() => Last(Config("bs_two"))?.Payload == "" && Last(Config("bs_three")) is { Payload.Length: > 0 }));
    }

    /// <summary>
    /// With control on, ON / OFF from Home Assistant start and stop the capture and the recording of the engine; the recording
    /// file lands in the recordings folder under the typed name.
    /// </summary>
    [Fact]
    public async Task CommandsOperateTheEngine()
    {
        await using var rig = await StartRig();
        var service = rig.App.Container.Resolve<ISettingsAccess>();
        Assert.True((await service.SaveAsync(Values(("mqtt.enabled", "true"), ("mqtt.host", "127.0.0.1"), ("mqtt.port", _port.ToString()), ("mqtt.prefix", "bs"),
            ("mqtt.id", "cmd"), ("mqtt.ha_control", "true")), false)).Ok);
        Assert.True(await Polling.UntilAsync(() => Last("bs/cmd/ha/state") is not null));
        Assert.True(await Polling.UntilAsync(() => _subscribed.Contains("bs/cmd/ha/record_name/set"))); // the last command topic

        await Publish("bs/cmd/ha/capture/set", "ON");
        Assert.True(await Polling.UntilAsync(() => rig.CallAsync("status").Result.Payload["running"]!.GetValue<bool>()));
        Assert.True(await Polling.UntilAsync(() => Last("bs/cmd/ha/state")?.Payload.Contains("\"capturing\":true") == true));

        await Publish("bs/cmd/ha/record_name/set", "ha-test");
        await Publish("bs/cmd/ha/record/set", "ON");
        Assert.True(await Polling.UntilAsync(() => rig.CallAsync("status").Result.Payload["recording"] is JsonObject));
        Assert.True(await Polling.UntilAsync(() => Last("bs/cmd/ha/state")?.Payload.Contains("\"recording_name\":\"ha-test\"") == true));
        await Publish("bs/cmd/ha/record/set", "OFF");
        Assert.True(await Polling.UntilAsync(() => rig.CallAsync("status").Result.Payload["recording"] is null));
        var files = Directory.GetFiles(Path.Combine(_dir, "rec"));
        Assert.Single(files);
        Assert.StartsWith("ha-test-", Path.GetFileName(files[0]));

        await Publish("bs/cmd/ha/record/set", "OFF"); // nothing recorded: an error result, no crash
        Assert.True(await Polling.UntilAsync(() => _seen.Count(m => m.Topic == "bs/cmd/ha/result" && m.Payload.Contains("\"ok\":false")) == 1));

        await Publish("bs/cmd/ha/record_name/set", "../escape");
        await Publish("bs/cmd/ha/record/set", "ON");
        Assert.True(await Polling.UntilAsync(() => Directory.GetFiles(Path.Combine(_dir, "rec")).Length == 2));
        Assert.All(Directory.GetFiles(Path.Combine(_dir, "rec")), f => Assert.Equal(Path.Combine(_dir, "rec"), Path.GetDirectoryName(f)));
        Assert.Contains(Directory.GetFiles(Path.Combine(_dir, "rec")), f => Path.GetFileName(f).StartsWith("ha-", StringComparison.Ordinal) && !Path.GetFileName(f).StartsWith("ha-test", StringComparison.Ordinal));

        await Publish("bs/cmd/ha/capture/set", "OFF");
        Assert.True(await Polling.UntilAsync(() => !rig.CallAsync("status").Result.Payload["running"]!.GetValue<bool>()));
    }
}
