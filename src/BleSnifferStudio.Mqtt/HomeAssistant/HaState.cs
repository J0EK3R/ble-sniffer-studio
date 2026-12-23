// The Home Assistant state message: built from the engine status, and the gate that keeps the update rate low.

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BleSnifferStudio.Link;
using BleSnifferStudio.Model;
using BleSnifferStudio.Recording;

namespace BleSnifferStudio.Mqtt.HomeAssistant;

/// <summary>
/// Helpers that read the engine status (the same JSON the <c>status</c> tool returns).
/// </summary>
internal static partial class HaStatus
{
    // "<stem>-<yyyyMMddTHHmmssfff>[-<n>].<ext>": what the recorder makes of the requested name.
    [GeneratedRegex(@"^(?<stem>.+?)-\d{8}T\d{9}(-\d+)?\.[A-Za-z0-9]+$")]
    private static partial Regex RecordedFileName();

    /// <summary>
    /// True while at least one dongle captures (several dongles: any of them).
    /// </summary>
    public static bool Capturing(JsonObject status) =>
        status["dongles"] is JsonArray dongles
            ? dongles.OfType<JsonObject>().Any(d => d["running"]?.GetValue<bool>() == true)
            : status["running"]?.GetValue<bool>() == true;

    /// <summary>
    /// The name a recording was requested with (file name without timestamp and extension), or an empty string when
    /// nothing is recorded or the name does not fit the recording name rules. Never a path.
    /// </summary>
    public static string RecordingName(JsonObject status)
    {
        if (status["recording"] is not JsonObject recording || recording["name"]?.GetValue<string>() is not { } file)
        {
            return "";
        }

        var match = RecordedFileName().Match(file);
        return match.Success && IsValidName(match.Groups["stem"].Value) ? match.Groups["stem"].Value : "";
    }

    /// <summary>
    /// True when the text is acceptable as a recording name (the rule of the recorder).
    /// </summary>
    public static bool IsValidName(string name)
    {
        try
        {
            RecordingFiles.CheckName(name);
            return true;
        }
        catch (RecordingException)
        {
            return false;
        }
    }

    /// <summary>
    /// Value of a counter of a <c>counters</c> object as a whole number (0 when missing).
    /// </summary>
    public static long Counter(JsonNode? counters, string key) => counters?[key] is { } value ? Json.AsLong(value) : 0;

    /// <summary>
    /// The followed device address, or <c>none</c>.
    /// </summary>
    public static string Following(JsonNode? follow) => follow?["addr"]?.GetValue<string>() is { Length: > 0 } addr ? addr : "none";
}

/// <summary>
/// Builds the state JSON and decides when a message is worth publishing. Home Assistant stores a row for every change, so:
/// discrete values (connected, mode, capturing, recording, followed device) are sent when they change, at most once per
/// <see cref="DiscreteGap"/>; continuous values (frames per second, CRC errors) only every <c>interval</c> and only when
/// the whole state differs. A message sent because of a discrete change repeats the continuous values of the last message.
/// </summary>
internal sealed class HaState(IClock clock, TimeSpan continuousInterval)
{
    /// <summary>
    /// Shortest time between two state messages (except forced ones).
    /// </summary>
    public static readonly TimeSpan DiscreteGap = TimeSpan.FromSeconds(1);

    private static readonly string[] ContinuousKeys = ["fps", "crc_errors"];

    private readonly object _lock = new();
    private JsonObject? _last; // the last message published
    private string? _lastDiscrete; // its discrete part
    private long _lastAtUs;
    private long _lastContinuousAtUs;

    /// <summary>
    /// Builds the complete state of the current status.
    /// </summary>
    /// <param name="status">Engine status.</param>
    /// <param name="pendingName">Recording name typed in Home Assistant (shown while nothing is recorded).</param>
    /// <param name="version">Application version.</param>
    public static JsonObject Build(JsonObject status, string pendingName, string version)
    {
        var multi = status["dongles"] is JsonArray;
        var counters = status["counters"];
        var recordingName = HaStatus.RecordingName(status);
        var state = new JsonObject
        {
            ["connected"] = status["link"]?.GetValue<string>() == LinkStates.Connected,
        };
        if (!multi)
        {
            state["mode"] = status["mode"]?.GetValue<string>() ?? "";
        }

        state["capturing"] = HaStatus.Capturing(status);
        state["recording"] = status["recording"] is JsonObject;
        state["recording_name"] = status["recording"] is JsonObject ? recordingName : pendingName;
        state["fps"] = HaStatus.Counter(counters, "rx_rate_per_s");
        state["crc_errors"] = HaStatus.Counter(counters, "crc_bad");
        if (!multi)
        {
            state["following"] = HaStatus.Following(status["follow"]);
        }

        state["version"] = version;
        if (status["dongles"] is JsonArray dongles)
        {
            state["dongles"] = Dongles(dongles);
        }

        return state;
    }

    // The per dongle part of the state, keyed by dongle id.
    private static JsonObject Dongles(JsonArray dongles)
    {
        var result = new JsonObject();
        foreach (var dongle in dongles.OfType<JsonObject>())
        {
            result[dongle["id"]!.GetValue<string>()] = new JsonObject
            {
                ["connected"] = dongle["link"]?.GetValue<string>() == LinkStates.Connected,
                ["mode"] = dongle["mode"]?.GetValue<string>() ?? "",
                ["capturing"] = dongle["running"]?.GetValue<bool>() == true,
                ["fps"] = HaStatus.Counter(dongle["counters"], "rx_rate_per_s"),
                ["crc_errors"] = HaStatus.Counter(dongle["counters"], "crc_bad"),
                ["following"] = HaStatus.Following(dongle["follow"]),
            };
        }

        return result;
    }

    /// <summary>
    /// Decides whether <paramref name="current"/> is to be published now.
    /// </summary>
    /// <param name="current">The state as built from the current status.</param>
    /// <param name="force">Publish at once whatever was sent before (announce, republish, after a command).</param>
    /// <returns>The JSON text to publish, or null when nothing is to be sent.</returns>
    public string? Next(JsonObject current, bool force)
    {
        lock (_lock)
        {
            var now = clock.NowUs();
            var discrete = DiscreteText(current);
            if (_last is null || force)
            {
                return Remember(current, discrete, now, now);
            }

            if (now - _lastAtUs < (long)DiscreteGap.TotalMicroseconds)
            {
                return null; // never more than one message per gap
            }

            if (now - _lastContinuousAtUs >= (long)continuousInterval.TotalMicroseconds)
            {
                if (Json.Dumps(current) == Json.Dumps(_last))
                {
                    _lastContinuousAtUs = now; // nothing changed: stay quiet, ask again after the interval
                    return null;
                }

                return Remember(current, discrete, now, now);
            }

            if (discrete != _lastDiscrete)
            {
                var message = (JsonObject)current.DeepClone();
                CopyContinuous(_last, message); // the fast changing numbers wait for their own interval
                return Remember(message, discrete, now, _lastContinuousAtUs);
            }

            return null;
        }
    }

    // Stores what is published and returns its text.
    private string Remember(JsonObject message, string discrete, long now, long continuousAt)
    {
        (_last, _lastDiscrete, _lastAtUs, _lastContinuousAtUs) = ((JsonObject)message.DeepClone(), discrete, now, continuousAt);
        return Json.Dumps(message);
    }

    // The state without the continuous values.
    private static string DiscreteText(JsonObject state)
    {
        var copy = (JsonObject)state.DeepClone();
        foreach (var key in ContinuousKeys)
        {
            copy.Remove(key);
        }

        if (copy["dongles"] is JsonObject dongles)
        {
            foreach (var dongle in dongles.Select(d => d.Value).OfType<JsonObject>())
            {
                foreach (var key in ContinuousKeys)
                {
                    dongle.Remove(key);
                }
            }
        }

        return Json.Dumps(copy);
    }

    // Overwrites the continuous values of target with those of source (dongles that exist in both).
    private static void CopyContinuous(JsonObject source, JsonObject target)
    {
        foreach (var key in ContinuousKeys)
        {
            target[key] = source[key]?.DeepClone();
        }

        if (source["dongles"] is JsonObject from && target["dongles"] is JsonObject to)
        {
            foreach (var (id, node) in to)
            {
                if (node is JsonObject dongle && from[id] is JsonObject old)
                {
                    foreach (var key in ContinuousKeys)
                    {
                        dongle[key] = old[key]?.DeepClone();
                    }
                }
            }
        }
    }
}
