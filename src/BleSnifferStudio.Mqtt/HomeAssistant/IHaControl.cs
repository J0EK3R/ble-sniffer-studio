// What Home Assistant may operate: the four actions behind the switches. Implemented by the host over the engine.

namespace BleSnifferStudio.Mqtt.HomeAssistant;

/// <summary>
/// An action was refused or failed for a reason that can be told to the user (its message goes into the result topic;
/// it must never contain a local file path).
/// </summary>
public sealed class HaControlException(string message) : Exception(message);

/// <summary>
/// The operations Home Assistant can trigger when <c>[mqtt] ha_control</c> is on. They behave like the MCP tools of the same
/// name (<c>start</c>, <c>stop</c>, <c>record_start</c>, <c>record_stop</c>).
/// </summary>
public interface IHaControl
{
    /// <summary>
    /// Starts capturing (<paramref name="dongle"/> null = all dongles).
    /// </summary>
    /// <exception cref="HaControlException">The engine refused.</exception>
    Task StartAsync(string? dongle, CancellationToken ct);

    /// <summary>
    /// Stops capturing (<paramref name="dongle"/> null = all dongles).
    /// </summary>
    /// <exception cref="HaControlException">The engine refused.</exception>
    Task StopAsync(string? dongle, CancellationToken ct);

    /// <summary>
    /// Starts a pcapng recording of all dongles; <paramref name="name"/> has already passed the recording name rules.
    /// </summary>
    /// <exception cref="HaControlException">Already recording, or the engine refused.</exception>
    Task RecordStartAsync(string name, CancellationToken ct);

    /// <summary>
    /// Finishes the recording.
    /// </summary>
    /// <exception cref="HaControlException">Nothing is recorded, or the engine refused.</exception>
    Task RecordStopAsync(CancellationToken ct);
}
