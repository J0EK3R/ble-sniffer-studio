// Abstraction of one MQTT broker connection so the publisher logic can be tested without a network.

namespace BleSnifferStudio.Mqtt;

/// <summary>
/// Connecting failed; <c>Message</c> is the text for <c>status.mqtt.last_error</c>.
/// </summary>
public sealed class MqttConnectException(string message) : Exception(message);

/// <summary>
/// A message received from the broker. The payload is never longer than <see cref="MaxInboundBytes"/>: a longer message
/// arrives with an empty payload and <see cref="Oversize"/> set, so a hostile publisher cannot make the application copy a large buffer.
/// </summary>
/// <param name="Topic">Topic the message was published to.</param>
/// <param name="Payload">Payload bytes (empty when <paramref name="Oversize"/>).</param>
/// <param name="Retain">True when the broker delivers a stored retained message (not a live one).</param>
/// <param name="Oversize">The payload was longer than <see cref="MqttInbound.MaxInboundBytes"/> and was dropped.</param>
public sealed record MqttInbound(string Topic, byte[] Payload, bool Retain, bool Oversize)
{
    /// <summary>
    /// Longest inbound payload that is passed on (commands and birth messages are a few bytes).
    /// </summary>
    public const int MaxInboundBytes = 80;
}

/// <summary>
/// One connection attempt/session. The last will (availability = offline, QoS 1, retained) is part of the connection.
/// </summary>
public interface IMqttConnection : IAsyncDisposable
{
    /// <summary>
    /// Raised once when an established connection is lost (argument: reason).
    /// </summary>
    event Action<string>? Lost;

    /// <summary>
    /// Connects to the broker.
    /// </summary>
    /// <exception cref="MqttConnectException">Broker unreachable or connection refused.</exception>
    Task ConnectAsync(CancellationToken ct);

    /// <summary>
    /// Raised for every message that matches a subscription. Handlers must be quick and must not throw (they run on the client's receive loop).
    /// </summary>
    event Action<MqttInbound>? MessageReceived;

    /// <summary>
    /// Publishes one message.
    /// </summary>
    Task PublishAsync(string topic, string payload, int qos, bool retain, CancellationToken ct);

    /// <summary>
    /// Subscribes to a topic filter on an established connection.
    /// </summary>
    /// <returns>True when the broker granted the subscription; false when it refused it (for example an access rule).</returns>
    Task<bool> SubscribeAsync(string topic, int qos, CancellationToken ct);

    /// <summary>
    /// Orderly disconnect (the broker does not send the last will).
    /// </summary>
    Task DisconnectAsync();
}

/// <summary>
/// Creates a fresh connection for every connect attempt.
/// </summary>
public interface IMqttConnectionFactory
{
    /// <summary>
    /// Creates a connection that registers <paramref name="willTopic"/> with payload <c>offline</c> (QoS 1, retained).
    /// </summary>
    IMqttConnection Create(string willTopic);
}
