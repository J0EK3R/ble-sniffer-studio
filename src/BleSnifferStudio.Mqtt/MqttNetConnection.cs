// IMqttConnection on top of MQTTnet (MQTT 3.1.1, like the Python bridge).

using System.Buffers;
using BleSnifferStudio.Config;
using MQTTnet;
using MQTTnet.Adapter;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace BleSnifferStudio.Mqtt;

/// <summary>
/// Creates MQTTnet connections for the given settings.
/// </summary>
public sealed class MqttNetConnectionFactory(MqttSettings settings) : IMqttConnectionFactory
{
    /// <inheritdoc />
    public IMqttConnection Create(string willTopic) => new MqttNetConnection(settings, willTopic);
}

/// <summary>
/// One MQTTnet client session.
/// </summary>
public sealed class MqttNetConnection : IMqttConnection
{
    private readonly MqttSettings _settings;
    private readonly IMqttClient _client;
    private readonly MqttClientOptions _options;
    private volatile bool _closing;

    /// <summary>
    /// Prepares the client (nothing is connected yet).
    /// </summary>
    public MqttNetConnection(MqttSettings settings, string willTopic)
    {
        _settings = settings;
        _client = new MqttClientFactory().CreateMqttClient();
        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer(settings.Host, settings.Port)
            .WithClientId(settings.ClientId)
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(settings.Keepalive))
            .WithCleanSession()
            .WithWillTopic(willTopic)
            .WithWillPayload("offline")
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithWillRetain();
        if (!string.IsNullOrEmpty(settings.Username))
        {
            builder.WithCredentials(settings.Username, settings.Password);
        }

        if (settings.Tls)
        {
            builder.WithTlsOptions(t =>
            {
                t.UseTls();
                if (settings.Insecure)
                {
                    t.WithCertificateValidationHandler(_ => true);
                }
                else if (!string.IsNullOrEmpty(settings.Cafile))
                {
                    t.WithTrustChain(new System.Security.Cryptography.X509Certificates.X509Certificate2Collection(
                        System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificateFromFile(settings.Cafile)));
                }
            });
        }

        _options = builder.Build();
        _client.ApplicationMessageReceivedAsync += OnReceived;
        _client.DisconnectedAsync += e =>
        {
            if (!_closing)
            {
                Lost?.Invoke(e.Exception?.Message ?? e.Reason.ToString());
            }

            return Task.CompletedTask;
        };
    }

    /// <inheritdoc />
    public event Action<string>? Lost;

    /// <inheritdoc />
    public event Action<MqttInbound>? MessageReceived;

    // Hands a received message to the subscribers; never throws and never keeps a payload longer than the limit.
    private Task OnReceived(MqttApplicationMessageReceivedEventArgs args)
    {
        try
        {
            var message = args.ApplicationMessage;
            var oversize = message.Payload.Length > MqttInbound.MaxInboundBytes;
            var payload = oversize ? [] : message.Payload.ToArray();
            MessageReceived?.Invoke(new MqttInbound(message.Topic, payload, message.Retain, oversize));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // a faulty handler must not break the receive loop of the client
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task ConnectAsync(CancellationToken ct)
    {
        try
        {
            var result = await _client.ConnectAsync(_options, ct);
            if (result.ResultCode != MqttClientConnectResultCode.Success)
            {
                throw new MqttConnectException($"connection refused: {result.ResultCode}"); // for example BadUserNameOrPassword
            }
        }
        catch (MqttConnectException)
        {
            throw; // already a readable refusal
        }
        catch (MqttConnectingFailedException ex)
        {
            throw new MqttConnectException($"connection refused: {ex.Message}"); // the broker answered but said no (v5: no result code property)
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            throw new MqttConnectException($"cannot connect to {_settings.Host}:{_settings.Port}");
        }
    }

    /// <inheritdoc />
    public async Task PublishAsync(string topic, string payload, int qos, bool retain, CancellationToken ct)
    {
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)qos)
            .WithRetainFlag(retain)
            .Build();
        await _client.PublishAsync(message, ct);
    }

    /// <inheritdoc />
    public async Task<bool> SubscribeAsync(string topic, int qos, CancellationToken ct)
    {
        var result = await _client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
            .WithTopicFilter(topic, (MqttQualityOfServiceLevel)qos).Build(), ct);
        // 0x00..0x02 are the granted QoS levels, 0x80 is a refusal (MQTT 3.1.1)
        return result.Items.All(i => i.ResultCode is MqttClientSubscribeResultCode.GrantedQoS0 or MqttClientSubscribeResultCode.GrantedQoS1
            or MqttClientSubscribeResultCode.GrantedQoS2);
    }

    /// <inheritdoc />
    public async Task DisconnectAsync()
    {
        _closing = true;
        if (_client.IsConnected)
        {
            await _client.DisconnectAsync();
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _closing = true;
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}
