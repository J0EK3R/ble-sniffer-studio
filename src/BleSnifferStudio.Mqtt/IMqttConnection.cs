// Abstraction of one MQTT broker connection so the publisher logic can be tested without a network.

namespace BleSnifferStudio.Mqtt;

/// <summary>
/// Connecting failed; <c>Message</c> is the text for <c>status.mqtt.last_error</c>.
/// </summary>
public sealed class MqttConnectException(string message) : Exception(message);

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
    /// Publishes one message.
    /// </summary>
    Task PublishAsync(string topic, string payload, int qos, bool retain, CancellationToken ct);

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
