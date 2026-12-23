// A small MQTT broker in the test process (MQTTnet server on loopback) that records everything published to it.

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace BleSnifferStudio.Mqtt.Tests;

/// <summary>
/// One message the broker saw.
/// </summary>
public sealed record BrokerMessage(string Topic, string Payload, bool Retain);

/// <summary>
/// In-process broker for tests: records published messages and subscriptions, can publish (also retained) itself.
/// </summary>
public sealed class InProcessBroker : IAsyncDisposable
{
    private readonly MqttServer _server;

    private InProcessBroker(MqttServer server, int port)
    {
        _server = server;
        Port = port;
        _server.InterceptingPublishAsync += args =>
        {
            var m = args.ApplicationMessage;
            Messages.Enqueue(new BrokerMessage(m.Topic, Encoding.UTF8.GetString(m.Payload.ToArray()), m.Retain));
            return Task.CompletedTask;
        };
        _server.InterceptingSubscriptionAsync += args =>
        {
            Subscriptions.Enqueue(args.TopicFilter.Topic);
            return Task.CompletedTask;
        };
    }

    /// <summary>Loopback port the broker listens on.</summary>
    public int Port { get; }

    /// <summary>Everything clients published (in order).</summary>
    public ConcurrentQueue<BrokerMessage> Messages { get; } = new();

    /// <summary>Topic filters clients subscribed to.</summary>
    public ConcurrentQueue<string> Subscriptions { get; } = new();

    /// <summary>
    /// Starts a broker on a free loopback port.
    /// </summary>
    public static async Task<InProcessBroker> StartAsync()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var options = new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointBoundIPAddress(IPAddress.Loopback)
            .WithDefaultEndpointPort(port).Build();
        var broker = new InProcessBroker(new MqttServerFactory().CreateMqttServer(options), port);
        await broker._server.StartAsync();
        return broker;
    }

    /// <summary>
    /// Publishes as the broker itself; a retained message is stored and delivered with the retain flag to later subscribers.
    /// </summary>
    public Task InjectAsync(string topic, string payload, bool retain = false) => InjectAsync(topic, Encoding.UTF8.GetBytes(payload), retain);

    /// <summary>
    /// Publishes raw bytes as the broker itself.
    /// </summary>
    public Task InjectAsync(string topic, byte[] payload, bool retain = false) => _server.InjectApplicationMessage(new InjectedMqttApplicationMessage(
        new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithRetainFlag(retain)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build()));

    /// <summary>
    /// The newest message to a topic, or null.
    /// </summary>
    public BrokerMessage? Last(string topic) => Messages.LastOrDefault(m => m.Topic == topic);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _server.StopAsync();
        _server.Dispose();
    }
}
