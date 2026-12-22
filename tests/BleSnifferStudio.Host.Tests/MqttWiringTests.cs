// The application with MQTT enabled: status tool reports the publisher, frames reach an in-process broker.

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using BleSnifferStudio.TestSupport;
using MQTTnet.Server;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class MqttWiringTests
{
    [Fact]
    public async Task FramesAndStatusReachTheBroker()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var seen = new ConcurrentQueue<(string Topic, string Payload)>();
        using var broker = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointPort(port).Build());
        broker.InterceptingPublishAsync += e =>
        {
            seen.Enqueue((e.ApplicationMessage.Topic, Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray())));
            return Task.CompletedTask;
        };
        await broker.StartAsync();
        try
        {
            await using var rig = await HostRig.StartAsync(tweak: s =>
            {
                s.Mqtt.Enabled = true;
                s.Mqtt.Host = "127.0.0.1";
                s.Mqtt.Port = port;
                s.Mqtt.Id = "wire";
                s.Mqtt.Prefix = "bs";
                s.Mqtt.ClientId = "bs-wire";
            });
            Assert.True(await Polling.UntilAsync(() => seen.Any(m => m.Topic == "bs/wire/availability" && m.Payload == "online")));
            await rig.CallAsync("configure", new System.Text.Json.Nodes.JsonObject { ["mode"] = "ble", ["start"] = true });
            rig.Dongle.EmitBle(5000, 37, -40, 1, 0, Lines.AdvIndTest);
            Assert.True(await Polling.UntilAsync(() => seen.Any(m => m.Topic == "bs/wire/frames/ble/112233445566")));
            var (status, _) = await rig.CallAsync("status");
            Assert.True(status["mqtt"]!["enabled"]!.GetValue<bool>());
            Assert.True(status["mqtt"]!["connected"]!.GetValue<bool>());
        }
        finally
        {
            await broker.StopAsync();
        }

        Assert.Contains(seen, m => m.Topic == "bs/wire/availability" && m.Payload == "offline"); // orderly shutdown
    }
}
