// The state dots of the settings tree: dongles and MQTT, read with the same rules as the status bar.

using System.Text.Json.Nodes;

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// How well a part of the application works. The order is the order of importance (a parent shows the worst of its leaves).
/// </summary>
public enum HealthLevel
{
    /// <summary>Switched off (grey, hollow).</summary>
    Off,

    /// <summary>Everything is connected.</summary>
    Ok,

    /// <summary>Partly connected or released.</summary>
    Warn,

    /// <summary>Not connected.</summary>
    Bad,
}

/// <summary>
/// A dot at a tree node: its level and the text that says the same in words (tooltip and screen reader). The dot is also drawn
/// in a different shape per level, so the colour is never the only signal.
/// </summary>
/// <param name="Level">How well it works.</param>
/// <param name="Text">The state in words, for example <c>MQTT: not connected</c>.</param>
public sealed record SettingsHealthMark(HealthLevel Level, string Text)
{
    /// <summary>
    /// The CSS class of the level.
    /// </summary>
    public string Css => Level.ToString().ToLowerInvariant();
}

/// <summary>
/// Works out the marks from the live status objects.
/// </summary>
public static class SettingsHealth
{
    private const int MaxErrorChars = 120;

    /// <summary>
    /// The mark of a source, or null for <see cref="HealthSource.None"/>.
    /// </summary>
    /// <param name="source">Which state to read.</param>
    /// <param name="engineStatus">The engine status (<c>link</c>, or <c>dongles</c> with several dongles).</param>
    /// <param name="mqttStatus">The MQTT status, null while MQTT is off.</param>
    public static SettingsHealthMark? Of(HealthSource source, JsonObject? engineStatus, JsonObject? mqttStatus) => source switch
    {
        HealthSource.Dongles => Dongles(engineStatus),
        HealthSource.Mqtt => Mqtt(mqttStatus),
        _ => null,
    };

    /// <summary>
    /// The most important of several marks (bad, warn, ok, off); null when there is none.
    /// </summary>
    public static SettingsHealthMark? Worst(IEnumerable<SettingsHealthMark?> marks) =>
        marks.Where(m => m is not null).OrderByDescending(m => m!.Level).FirstOrDefault();

    // Same rules as the status bar: connected = ok, released = warn, anything else = bad; several dongles are summed up.
    private static SettingsHealthMark Dongles(JsonObject? status)
    {
        var states = status?["dongles"] is JsonArray { Count: > 0 } list
            ? list.Select(d => d?["link"]?.ToString() ?? "").Where(l => l != "disabled").ToList()
            : [status?["link"]?.ToString() ?? ""];
        var connected = states.Count(l => l == "connected");
        if (states.Count > 0 && connected == states.Count)
        {
            return new(HealthLevel.Ok, states.Count == 1 ? "Dongle: connected" : $"Dongles: all {states.Count} connected");
        }

        if (connected > 0 || states.Contains("released"))
        {
            return new(HealthLevel.Warn, connected > 0 ? $"Dongles: {connected} of {states.Count} connected" : "Dongle: released to another program");
        }

        return new(HealthLevel.Bad, states.Count == 1 ? "Dongle: not connected" : "Dongles: none connected");
    }

    // MQTT off = grey; connected = ok; else bad with the last error of the broker connection.
    private static SettingsHealthMark Mqtt(JsonObject? status)
    {
        if (status is null)
        {
            return new(HealthLevel.Off, "MQTT: off");
        }

        if (status["connected"]?.GetValue<bool>() == true)
        {
            return new(HealthLevel.Ok, "MQTT: connected");
        }

        var error = status["last_error"]?.ToString();
        if (error is { Length: > MaxErrorChars })
        {
            error = error[..MaxErrorChars] + "...";
        }

        return new(HealthLevel.Bad, "MQTT: not connected" + (string.IsNullOrEmpty(error) ? "" : $" (last error: {error})"));
    }
}
