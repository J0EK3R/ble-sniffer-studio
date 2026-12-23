// The "Test connection" of the settings page: success, refusal, timeout, and the password never in the answer.

using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public class ConnectionTesterTests
{
    // A connection that behaves as scripted.
    private sealed class ScriptedConnection(Func<CancellationToken, Task> connect) : IMqttConnection
    {
        public bool Disconnected;

        public event Action<string>? Lost { add { } remove { } }

        public event Action<MqttInbound>? MessageReceived { add { } remove { } }

        public Task<bool> SubscribeAsync(string topic, int qos, CancellationToken ct) => throw new InvalidOperationException("a test never subscribes");

        public Task ConnectAsync(CancellationToken ct) => connect(ct);

        public Task PublishAsync(string topic, string payload, int qos, bool retain, CancellationToken ct) => throw new InvalidOperationException("a test never publishes");

        public Task DisconnectAsync()
        {
            Disconnected = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ScriptedFactory(ScriptedConnection connection) : IMqttConnectionFactory
    {
        public string? WillTopic;

        public IMqttConnection Create(string willTopic)
        {
            WillTopic = willTopic;
            return connection;
        }
    }

    private static readonly MqttSettings Settings = new() { Host = "broker", Port = 1883, Prefix = "p", Id = "me", Password = "s3cret-pw" };

    /// <summary>
    /// A broker that accepts: ok, disconnected in an orderly way, nothing published.
    /// </summary>
    [Fact]
    public async Task SuccessConnectsAndDisconnects()
    {
        var connection = new ScriptedConnection(_ => Task.CompletedTask);
        var factory = new ScriptedFactory(connection);
        var result = await MqttConnectionTester.TestAsync(Settings, factory);
        Assert.True(result.Ok);
        Assert.Contains("broker:1883", result.Message);
        Assert.True(connection.Disconnected);
        Assert.Equal("p/me/connection-test", factory.WillTopic);
    }

    /// <summary>
    /// A refusal shows the broker's reason; a silent broker ends with a timeout message; neither shows the password.
    /// </summary>
    [Fact]
    public async Task RefusalAndTimeoutAreReportedWithoutThePassword()
    {
        var refused = await MqttConnectionTester.TestAsync(Settings,
            new ScriptedFactory(new ScriptedConnection(_ => throw new MqttConnectException("connection refused: BadUserNameOrPassword for s3cret-pw"))));
        Assert.False(refused.Ok);
        Assert.Contains("BadUserNameOrPassword", refused.Message);
        Assert.DoesNotContain("s3cret-pw", refused.Message); // even if a library echoes it

        var silent = await MqttConnectionTester.TestAsync(Settings, new ScriptedFactory(new ScriptedConnection(ct => Task.Delay(Timeout.Infinite, ct))),
            TimeSpan.FromMilliseconds(100));
        Assert.False(silent.Ok);
        Assert.Contains("No answer", silent.Message);

        var broken = await MqttConnectionTester.TestAsync(Settings, new ScriptedFactory(new ScriptedConnection(_ => throw new IOException("TLS handshake failed: s3cret-pw"))));
        Assert.False(broken.Ok);
        Assert.Contains("TLS handshake failed", broken.Message);
        Assert.DoesNotContain("s3cret-pw", broken.Message);
    }
}
