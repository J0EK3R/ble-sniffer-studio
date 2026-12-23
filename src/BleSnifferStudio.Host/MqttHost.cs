// Owns the MQTT publisher of the running application and can replace it while the program runs.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Mqtt;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// Creates connections for given MQTT settings (the real client, or the fake of a test).
/// </summary>
public sealed class MqttConnectionSource(StudioOptions options)
{
    /// <summary>
    /// The connection factory for <paramref name="settings"/>.
    /// </summary>
    public IMqttConnectionFactory For(MqttSettings settings) => options.MqttConnections ?? new MqttNetConnectionFactory(settings);
}

/// <summary>
/// The single place that knows the current <see cref="MqttPublisher"/>. MCP, the status bar and the settings read its
/// state through <see cref="Status"/>; <see cref="ApplyAsync"/> swaps the publisher (old one: publishes offline and
/// disconnects; new one: connects) without a restart.
/// </summary>
public sealed class MqttHost(Settings settings, SnifferEngine engine, MqttConnectionSource connections, ISecretStore? secrets, ILogger log) : IAsyncDisposable
{
    /// <summary>
    /// Name of the MQTT password in the secret store.
    /// </summary>
    public const string PasswordSecret = "mqtt-password";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string? _environmentPassword = settings.Mqtt.Password; // the loader only fills it from the environment
    private MqttPublisher? _current;
    private bool _disposed;

    /// <summary>
    /// The running publisher, null while MQTT is off.
    /// </summary>
    public MqttPublisher? Current => _current;

    /// <summary>
    /// State for the status tool, the status bar and the settings page; null while MQTT is off.
    /// </summary>
    public JsonObject? Status() => _current?.Status();

    /// <summary>
    /// The password to use: the environment wins, else the stored one.
    /// </summary>
    public string? Password() => _environmentPassword ?? ReadStored().Value;

    /// <summary>
    /// True when a password is stored and readable (the value never leaves this class).
    /// </summary>
    public bool HasStoredPassword => ReadStored().Value is { Length: > 0 };

    /// <summary>
    /// True when a stored password exists but cannot be read (damaged, or protected for another user or PC). The
    /// application keeps running without it; entering a new password repairs the store.
    /// </summary>
    public bool StoredPasswordUnreadable => ReadStored().Unreadable;

    // Reads the stored password; a damaged store is a warning, never an exception (the app must always start).
    private (string? Value, bool Unreadable) ReadStored()
    {
        try
        {
            return (secrets?.Read(PasswordSecret), false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            log.LogWarning("the stored MQTT password cannot be read ({Reason}); enter it again on the Settings page", ex.GetType().Name); // never a value
            return (null, true);
        }
    }

    /// <summary>
    /// Stores the password in the secret store, or removes it (null). The next <see cref="ApplyAsync"/> uses it.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no secret store (no data directory).</exception>
    public void SetPassword(string? password)
    {
        var store = secrets ?? throw new InvalidOperationException("there is no place to store a secret");
        if (string.IsNullOrEmpty(password))
        {
            store.Delete(PasswordSecret);
        }
        else
        {
            store.Write(PasswordSecret, password);
        }
    }

    /// <summary>
    /// Starts the publisher of the loaded settings (nothing when MQTT is off).
    /// </summary>
    public async Task StartAsync()
    {
        settings.Mqtt.Password = Password();
        await ApplyAsync(settings.Mqtt);
    }

    /// <summary>
    /// Replaces the running publisher by one built from <paramref name="mqtt"/> (none when it is disabled).
    /// </summary>
    /// <param name="mqtt">The new settings; its password is filled in here.</param>
    public async Task ApplyAsync(MqttSettings mqtt)
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            mqtt.Password = Password(); // read first: whatever happens later, the old publisher is not dropped for nothing
            var old = _current;
            _current = null;
            if (old is not null)
            {
                engine.Unsubscribe(old);
                await old.DisposeAsync(); // publishes offline while the old session is still there
            }

            settings.Mqtt = mqtt;
            if (!mqtt.Enabled)
            {
                return;
            }

            var publisher = new MqttPublisher(mqtt, engine.Status, connections.For(mqtt), null, null, log, settings.Dissect.MqttDecoded ? engine.Dissection : null,
                new EngineHaControl(engine), settings.DataDir);
            engine.Subscribe(publisher);
            publisher.Start();
            _current = publisher;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _disposed = true;
            if (_current is { } publisher)
            {
                _current = null;
                await publisher.DisposeAsync(); // publishes offline
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
