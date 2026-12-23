// "Test connection" of the settings page: connect once with the given settings, report, disconnect.

using BleSnifferStudio.Config;

namespace BleSnifferStudio.Mqtt;

/// <summary>
/// Outcome of a connection test.
/// </summary>
/// <param name="Ok">The broker accepted the connection.</param>
/// <param name="Message">What to tell the operator; never contains the password.</param>
public sealed record MqttTestResult(bool Ok, string Message);

/// <summary>
/// Connects to a broker without publishing anything and without keeping the connection.
/// </summary>
public static class MqttConnectionTester
{
    /// <summary>
    /// Longest wait for the broker.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Tries to connect with <paramref name="settings"/>.
    /// </summary>
    /// <param name="settings">Broker, TLS, credentials as they would be used.</param>
    /// <param name="factory">Creates the connection (a test passes a fake).</param>
    /// <param name="timeout">Longest wait; null = <see cref="DefaultTimeout"/>.</param>
    public static async Task<MqttTestResult> TestAsync(MqttSettings settings, IMqttConnectionFactory factory, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? DefaultTimeout);
        await using var connection = factory.Create($"{settings.Prefix}/{settings.Id}/connection-test");
        try
        {
            await connection.ConnectAsync(cts.Token);
            await connection.DisconnectAsync(); // orderly: the broker does not send a last will
            return new MqttTestResult(true, $"Connected to {settings.Host}:{settings.Port}.");
        }
        catch (OperationCanceledException)
        {
            return new MqttTestResult(false, $"No answer from {settings.Host}:{settings.Port} within {(timeout ?? DefaultTimeout).TotalSeconds:0} seconds.");
        }
        catch (MqttConnectException ex)
        {
            return new MqttTestResult(false, Scrub(ex.Message, settings.Password));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new MqttTestResult(false, Scrub($"The connection failed: {ex.Message}", settings.Password));
        }
    }

    // Defensive: whatever a library puts into a message, the password is not part of it.
    private static string Scrub(string text, string? password) =>
        string.IsNullOrEmpty(password) ? text : text.Replace(password, "***", StringComparison.Ordinal);
}
