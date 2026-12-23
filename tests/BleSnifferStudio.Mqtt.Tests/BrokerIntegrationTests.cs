// The real MQTTnet connection against an in-process MQTTnet broker on loopback (no external broker needed).
// A tiny TCP proxy between client and broker lets a test cut the connection abruptly (last will).

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using MQTTnet;
using MQTTnet.Server;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public sealed class BrokerIntegrationTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<(string Topic, string Payload, bool Retain)> _seen = new();
    private readonly List<IAsyncDisposable> _cleanup = [];
    private MqttServer _server = null!;
    private int _brokerPort;
    private TcpProxy _proxy = null!;

    public async ValueTask InitializeAsync()
    {
        _brokerPort = FreePort();
        var options = new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointBoundIPAddress(IPAddress.Loopback)
            .WithDefaultEndpointPort(_brokerPort).Build();
        _server = new MqttServerFactory().CreateMqttServer(options);
        _server.InterceptingPublishAsync += args =>
        {
            var m = args.ApplicationMessage;
            _seen.Enqueue((m.Topic, Encoding.UTF8.GetString(m.Payload.ToArray()), m.Retain));
            return Task.CompletedTask;
        };
        await _server.StartAsync();
        _proxy = TcpProxy.Start(_brokerPort);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var item in Enumerable.Reverse(_cleanup))
        {
            await item.DisposeAsync();
        }

        await _proxy.DisposeAsync();
        await _server.StopAsync();
        _server.Dispose();
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private MqttPublisher NewPublisher(int port, Action<MqttSettings>? tweak = null)
    {
        var settings = new MqttSettings { Enabled = true, Host = "127.0.0.1", Port = port, Id = "it", Prefix = "bs", ClientId = "bs-it-" + Guid.NewGuid().ToString("N")[..8], Keepalive = 30 };
        tweak?.Invoke(settings);
        var publisher = new MqttPublisher(settings, () => JsonNode.Parse(
            "{\"fw\":\"2.1.0\",\"link\":\"connected\",\"mode\":\"ble\",\"running\":true,\"port\":\"SIM0\",\"follow\":null,\"buffer\":{\"last_seq\":1},\"counters\":{}}")!.AsObject(),
            new MqttNetConnectionFactory(settings), null,
            new MqttPublisherOptions { ReconnectInitial = TimeSpan.FromMilliseconds(50), ReconnectMax = TimeSpan.FromMilliseconds(200) });
        _cleanup.Add(publisher);
        publisher.Start();
        return publisher;
    }

    private bool Seen(string topic, string? payload = null) => _seen.Any(m => m.Topic == topic && (payload is null || m.Payload.Contains(payload)));

    private static Frame Adv() => new()
    {
        Kind = FrameKinds.Ble, TsUs = 1_700_000_000_000_000, DevUs = 1000, Channel = 37, Rssi = -50, CrcOk = true, Pdu = [1, 2, 3], Data = [1, 2, 3],
        Decoded = new FieldBag { ["pdu"] = "ADV_IND", ["adv"] = "11:22:33:44:55:66", ["tx"] = 1, ["aa"] = "8E89BED6" },
    };

    [Fact]
    public async Task PublishesAvailabilityStatusFramesAndMarkers()
    {
        var publisher = NewPublisher(_brokerPort);
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        Assert.True(Seen("bs/it/availability", "online"));
        Assert.Contains(_seen, m => m.Topic == "bs/it/availability" && m.Retain);
        Assert.True(await Polling.UntilAsync(() => Seen("bs/it/status", "\"online\":true")));
        publisher.Offer(Adv());
        publisher.Offer(new Frame { Kind = FrameKinds.Mark, TsUs = 1_700_000_000_000_000, Label = "hello" });
        Assert.True(await Polling.UntilAsync(() => Seen("bs/it/frames/ble/112233445566", "ADV_IND") && Seen("bs/it/marker", "hello")));
    }

    [Fact]
    public async Task OrderlyStopPublishesRetainedOffline()
    {
        var publisher = NewPublisher(_brokerPort);
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        await publisher.DisposeAsync();
        Assert.True(await Polling.UntilAsync(() => _seen.Any(m => m.Topic == "bs/it/availability" && m.Payload == "offline" && m.Retain)));
    }

    [Fact]
    public async Task AbruptLossSendsLastWillAndPublisherReconnects()
    {
        var publisher = NewPublisher(_proxy.Port);
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        _proxy.CutAll();
        Assert.True(await Polling.UntilAsync(() => _seen.Any(m => m.Topic == "bs/it/availability" && m.Payload == "offline" && m.Retain)));
        Assert.True(await Polling.UntilAsync(() => publisher.Connected && _seen.Count(m => m.Payload == "online" && m.Topic == "bs/it/availability") >= 2));
    }

    [Fact]
    public async Task UnreachableBrokerReportsErrorAndConnectsLater()
    {
        var port = FreePort(); // nothing listens yet
        var publisher = NewPublisher(port);
        Assert.True(await Polling.UntilAsync(() => publisher.Status()["connect_failures"]!.Num() >= 1));
        Assert.Equal($"cannot connect to 127.0.0.1:{port}", publisher.Status()["last_error"]!.GetValue<string>());
        var late = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointPort(port).Build());
        await late.StartAsync();
        try
        {
            Assert.True(await Polling.UntilAsync(() => publisher.Connected));
            Assert.Equal(0, publisher.Status()["connect_failures"]!.Num());
        }
        finally
        {
            await publisher.DisposeAsync();
            await late.StopAsync();
            late.Dispose();
        }
    }

    [Fact]
    public async Task LateSubscriberGetsRetainedOnlineAndStatus()
    {
        var publisher = NewPublisher(_brokerPort);
        Assert.True(await Polling.UntilAsync(() => publisher.Connected && Seen("bs/it/status")));
        var received = new ConcurrentQueue<(string Topic, string Payload)>();
        using var watcher = new MqttClientFactory().CreateMqttClient();
        watcher.ApplicationMessageReceivedAsync += e =>
        {
            received.Enqueue((e.ApplicationMessage.Topic, Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray())));
            return Task.CompletedTask;
        };
        await watcher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", _brokerPort).Build());
        await watcher.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter("bs/it/#").Build());
        Assert.True(await Polling.UntilAsync(() => received.Any(m => m.Topic == "bs/it/availability" && m.Payload == "online") && received.Any(m => m.Topic == "bs/it/status")));
    }

    [Fact]
    public async Task FloodWithStalledBrokerDoesNotSlowTheCaller()
    {
        var publisher = NewPublisher(_brokerPort, s =>
        {
            s.QueueSize = 500;
            s.AdvDedupeMs = 0;
            s.MaxPerTopicPerS = 1_000_000;
            s.MaxTotalPerS = 1_000_000;
        });
        Assert.True(await Polling.UntilAsync(() => publisher.Connected));
        await _server.StopAsync(); // the broker disappears while the capture keeps running
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 100_000; i++)
        {
            publisher.Offer(Adv());
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"offering took {watch.Elapsed}");
        await _server.StartAsync(); // let DisposeAsync stop it cleanly
    }

    // Forwards loopback connections to the broker; CutAll resets them.
    private sealed class TcpProxy : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly ConcurrentBag<TcpClient> _sockets = [];
        private readonly CancellationTokenSource _stop = new();

        private TcpProxy(TcpListener listener, int brokerPort)
        {
            _listener = listener;
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = Task.Run(() => AcceptLoopAsync(brokerPort));
        }

        public int Port { get; }

        public static TcpProxy Start(int brokerPort)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return new TcpProxy(listener, brokerPort);
        }

        public void CutAll()
        {
            foreach (var socket in _sockets)
            {
                try
                {
                    socket.Client.LingerState = new LingerOption(true, 0); // reset instead of a graceful close
                    socket.Close();
                }
                catch (Exception)
                {
                    // already closed
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            CutAll();
            return ValueTask.CompletedTask;
        }

        private async Task AcceptLoopAsync(int brokerPort)
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    var upstream = new TcpClient();
                    await upstream.ConnectAsync(IPAddress.Loopback, brokerPort, _stop.Token);
                    _sockets.Add(client);
                    _sockets.Add(upstream);
                    _ = Pump(client, upstream);
                    _ = Pump(upstream, client);
                }
            }
            catch (Exception)
            {
                // listener closed
            }
        }

        private static async Task Pump(TcpClient from, TcpClient to)
        {
            try
            {
                await from.GetStream().CopyToAsync(to.GetStream());
            }
            catch (Exception)
            {
                // connection cut
            }
            finally
            {
                try
                {
                    to.Close();
                }
                catch (Exception)
                {
                    // already closed
                }
            }
        }
    }
}
