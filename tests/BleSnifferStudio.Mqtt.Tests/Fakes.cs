// Test doubles: manual clock and a scriptable in-memory MQTT connection.

using System.Collections.Concurrent;
using BleSnifferStudio.Mqtt;

namespace BleSnifferStudio.Mqtt.Tests;

/// <summary>
/// Clock that only moves when told to.
/// </summary>
public sealed class ManualClock : IClock
{
    private long _us = 1_000_000_000;

    public long NowUs() => Interlocked.Read(ref _us);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _us, (long)by.TotalMicroseconds);
}

/// <summary>
/// One published message.
/// </summary>
public sealed record Published(string Topic, string Payload, int Qos, bool Retain);

/// <summary>
/// In-memory broker connection: records messages, can refuse connects, stall publishes and drop the link.
/// </summary>
public sealed class FakeConnection(FakeFactory owner, string willTopic) : IMqttConnection
{
    public string WillTopic { get; } = willTopic;

    public event Action<string>? Lost;

    public Task ConnectAsync(CancellationToken ct)
    {
        owner.Attempts++;
        if (owner.RefuseNext > 0)
        {
            owner.RefuseNext--;
            throw new MqttConnectException("cannot connect to fake:1883");
        }

        owner.Current = this;
        return Task.CompletedTask;
    }

    public async Task PublishAsync(string topic, string payload, int qos, bool retain, CancellationToken ct)
    {
        if (topic.EndsWith("/status", StringComparison.Ordinal) && owner.StatusGate is { } gate)
        {
            await gate.Task.WaitAsync(ct); // the announcement is held up after "online" was published
        }

        if (owner.Stalled)
        {
            await Task.Delay(Timeout.Infinite, ct); // a broker that never acknowledges
        }

        owner.Messages.Enqueue(new Published(topic, payload, qos, retain));
    }

    public Task DisconnectAsync() => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void Drop(string reason) => Lost?.Invoke(reason);
}

/// <summary>
/// Creates <see cref="FakeConnection"/>s and keeps what they published.
/// </summary>
public sealed class FakeFactory : IMqttConnectionFactory
{
    public ConcurrentQueue<Published> Messages { get; } = new();

    public volatile int Attempts;

    public volatile int RefuseNext;

    public volatile bool Stalled;

    // When set, publishing the status waits for it (the session stays "being announced").
    public volatile TaskCompletionSource? StatusGate;

    public volatile FakeConnection? Current;

    // Set to make Create fail like a client that cannot be set up (unreadable CA file).
    public volatile bool FailCreate;

    public IMqttConnection Create(string willTopic) =>
        FailCreate ? throw new IOException("cannot read the CA file") : new FakeConnection(this, willTopic);

    public List<Published> Snapshot() => [.. Messages];
}
