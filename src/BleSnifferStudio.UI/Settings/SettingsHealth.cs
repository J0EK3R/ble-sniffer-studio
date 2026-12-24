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
    /// Turns an English format text and its arguments into the text of the UI language. The default only formats (English).
    /// </summary>
    /// <param name="format">English text with <c>{0}</c> placeholders; also the resource key.</param>
    /// <param name="args">The values of the placeholders.</param>
    public delegate string Translate(string format, params object[] args);

    private static string English(string format, params object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args);

    /// <summary>
    /// The mark of a source, or null for <see cref="HealthSource.None"/>.
    /// </summary>
    /// <param name="source">Which state to read.</param>
    /// <param name="engineStatus">The engine status (<c>link</c>, or <c>dongles</c> with several dongles).</param>
    /// <param name="mqttStatus">The MQTT status, null while MQTT is off.</param>
    /// <param name="t">Translates the texts of the marks; null keeps English.</param>
    public static SettingsHealthMark? Of(HealthSource source, JsonObject? engineStatus, JsonObject? mqttStatus, Translate? t = null) => source switch
    {
        HealthSource.Dongles => Dongles(engineStatus, t ?? English),
        HealthSource.Mqtt => Mqtt(mqttStatus, t ?? English),
        _ => null,
    };

    /// <summary>
    /// The most important of several marks (bad, warn, ok, off); null when there is none.
    /// </summary>
    public static SettingsHealthMark? Worst(IEnumerable<SettingsHealthMark?> marks) =>
        marks.Where(m => m is not null).OrderByDescending(m => m!.Level).FirstOrDefault();

    // Same rules as the status bar: connected = ok, released = warn, anything else = bad; several dongles are summed up.
    private static SettingsHealthMark Dongles(JsonObject? status, Translate t)
    {
        var states = status?["dongles"] is JsonArray { Count: > 0 } list
            ? list.Select(d => d?["link"]?.ToString() ?? "").Where(l => l != "disabled").ToList()
            : [status?["link"]?.ToString() ?? ""];
        var connected = states.Count(l => l == "connected");
        if (states.Count > 0 && connected == states.Count)
        {
            return new(HealthLevel.Ok, states.Count == 1 ? t("Dongle: connected") : t("Dongles: all {0} connected", states.Count));
        }

        if (connected > 0 || states.Contains("released"))
        {
            return new(HealthLevel.Warn, connected > 0 ? t("Dongles: {0} of {1} connected", connected, states.Count) : t("Dongle: released to another program"));
        }

        return new(HealthLevel.Bad, states.Count == 1 ? t("Dongle: not connected") : t("Dongles: none connected"));
    }

    // MQTT off = grey; connected = ok; else bad with the last error of the broker connection.
    private static SettingsHealthMark Mqtt(JsonObject? status, Translate t)
    {
        if (status is null)
        {
            return new(HealthLevel.Off, t("MQTT: off"));
        }

        if (status["connected"]?.GetValue<bool>() == true)
        {
            return new(HealthLevel.Ok, t("MQTT: connected"));
        }

        var error = status["last_error"]?.ToString();
        if (error is { Length: > MaxErrorChars })
        {
            error = error[..MaxErrorChars] + "...";
        }

        return new(HealthLevel.Bad, string.IsNullOrEmpty(error) ? t("MQTT: not connected") : t("MQTT: not connected (last error: {0})", error));
    }
}
