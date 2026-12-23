// The real MQTTnet connection receives messages: subscription, retain flag, oversize guard.

using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public sealed class InboundMessageTests
{
    private static MqttNetConnection Connection(int port) => new(
        new MqttSettings { Host = "127.0.0.1", Port = port, ClientId = "in-" + Guid.NewGuid().ToString("N")[..8], Keepalive = 30 }, "t/availability");

    /// <summary>
    /// A subscribed connection sees live messages with Retain = false and stored retained ones with Retain = true.
    /// </summary>
    [Fact]
    public async Task ReceivesLiveAndRetainedMessagesWithTheRetainFlag()
    {
        await using var broker = await InProcessBroker.StartAsync();
        await broker.InjectAsync("t/stale", "ON", retain: true);
        await using var connection = Connection(broker.Port);
        var seen = new System.Collections.Concurrent.ConcurrentQueue<MqttInbound>();
        connection.MessageReceived += seen.Enqueue;
        await connection.ConnectAsync(CancellationToken.None);
        Assert.True(await connection.SubscribeAsync("t/#", 1, CancellationToken.None));
        Assert.True(await Polling.UntilAsync(() => seen.Any(m => m.Topic == "t/stale")));
        Assert.True(seen.Single(m => m.Topic == "t/stale").Retain);

        await broker.InjectAsync("t/live", "OFF");
        Assert.True(await Polling.UntilAsync(() => seen.Any(m => m.Topic == "t/live")));
        var live = seen.Single(m => m.Topic == "t/live");
        Assert.False(live.Retain);
        Assert.Equal("OFF", System.Text.Encoding.UTF8.GetString(live.Payload));
        Assert.Contains("t/#", broker.Subscriptions);
    }

    /// <summary>
    /// A payload above the limit is reported as oversize with an empty payload (80 bytes still pass).
    /// </summary>
    [Fact]
    public async Task OversizePayloadIsNotCopied()
    {
        await using var broker = await InProcessBroker.StartAsync();
        await using var connection = Connection(broker.Port);
        var seen = new System.Collections.Concurrent.ConcurrentQueue<MqttInbound>();
        connection.MessageReceived += seen.Enqueue;
        await connection.ConnectAsync(CancellationToken.None);
        await connection.SubscribeAsync("t/#", 1, CancellationToken.None);
        await broker.InjectAsync("t/ok", new string('a', MqttInbound.MaxInboundBytes));
        await broker.InjectAsync("t/big", new string('a', MqttInbound.MaxInboundBytes + 1));
        Assert.True(await Polling.UntilAsync(() => seen.Count == 2));
        Assert.False(seen.Single(m => m.Topic == "t/ok").Oversize);
        Assert.Equal(MqttInbound.MaxInboundBytes, seen.Single(m => m.Topic == "t/ok").Payload.Length);
        var big = seen.Single(m => m.Topic == "t/big");
        Assert.True(big.Oversize);
        Assert.Empty(big.Payload);
    }

    /// <summary>
    /// A handler that throws does not break the receive loop.
    /// </summary>
    [Fact]
    public async Task ThrowingHandlerDoesNotStopLaterMessages()
    {
        await using var broker = await InProcessBroker.StartAsync();
        await using var connection = Connection(broker.Port);
        var count = 0;
        connection.MessageReceived += _ =>
        {
            Interlocked.Increment(ref count);
            throw new InvalidOperationException("faulty subscriber");
        };
        await connection.ConnectAsync(CancellationToken.None);
        await connection.SubscribeAsync("t/#", 1, CancellationToken.None);
        await broker.InjectAsync("t/1", "x");
        await broker.InjectAsync("t/2", "x");
        Assert.True(await Polling.UntilAsync(() => Volatile.Read(ref count) == 2));
    }
}
