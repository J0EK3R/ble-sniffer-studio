// What Home Assistant may operate, implemented over the engine (the same calls as the MCP tools start / stop / record_*).

using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.Mqtt.HomeAssistant;
using BleSnifferStudio.Recording;

namespace BleSnifferStudio.Host;

/// <summary>
/// <see cref="IHaControl"/> over a <see cref="SnifferEngine"/>. Domain errors of the engine become
/// <see cref="HaControlException"/> (their text names no local path); anything else is left to the caller, which reports
/// "internal error" and logs it.
/// </summary>
public sealed class EngineHaControl(SnifferEngine engine) : IHaControl
{
    /// <inheritdoc />
    public Task StartAsync(string? dongle, CancellationToken ct) => Translate(() => engine.StartAsync(dongle, ct));

    /// <inheritdoc />
    public Task StopAsync(string? dongle, CancellationToken ct) => Translate(() => engine.StopAsync(dongle, ct));

    /// <inheritdoc />
    public Task RecordStartAsync(string name, CancellationToken ct) => Translate(() => Task.Run(() =>
    {
        if (!HaStatus.Capturing(engine.Status()))
        {
            throw new RecordingException("capture is not running; start it first");
        }

        return engine.RecordStart(name, RecordingFiles.FormatPcapng);
    }, ct));

    /// <inheritdoc />
    public Task RecordStopAsync(CancellationToken ct) => Translate(() => Task.Run(engine.RecordStop, ct));

    // Runs an engine call; the engine's own error types are passed on as readable control errors.
    private static async Task Translate(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception ex) when (ex is ConfigException or RecordingException or DongleException)
        {
            throw new HaControlException(ex.Message);
        }
    }
}
