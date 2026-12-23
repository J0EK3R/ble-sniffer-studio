// The small file that remembers which Home Assistant device this application published last, so it can be removed later.

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Mqtt.HomeAssistant;

/// <summary>
/// What was published to the broker last: where the device lives and which entity set it carried.
/// </summary>
/// <param name="DiscoveryPrefix">Discovery prefix of the config topic.</param>
/// <param name="NodeId">Node id of the config topic.</param>
/// <param name="Control">Whether the entity set was the control one (switches) or the read-only one.</param>
/// <param name="Dongles">Dongle ids that had entities (several dongles only).</param>
internal sealed record HaPublished(string DiscoveryPrefix, string NodeId, bool Control, IReadOnlyList<string> Dongles)
{
    /// <summary>
    /// The config topic of the device.
    /// </summary>
    public string ConfigTopic => HaIdentity.ConfigTopicOf(DiscoveryPrefix, NodeId);

    /// <summary>
    /// True when the entity set (control flag, dongle ids) differs, so Home Assistant must be told to forget the old entities first.
    /// </summary>
    public bool SameEntitySet(HaPublished other) => Control == other.Control && Dongles.SequenceEqual(other.Dongles);
}

/// <summary>
/// <c>ha-discovery.json</c> in the data directory. Without a directory (tests, no data directory) nothing is stored.
/// A damaged or unwritable file is never an error: the worst case is an entity that stays in Home Assistant.
/// </summary>
internal sealed class HaStateFile(string? directory, ILogger log)
{
    private const string FileName = "ha-discovery.json";

    private string? Path => directory is null ? null : System.IO.Path.Combine(directory, FileName);

    /// <summary>
    /// The remembered state, or null (no file, damaged file, no directory).
    /// </summary>
    public HaPublished? Read()
    {
        try
        {
            if (Path is null || !File.Exists(Path))
            {
                return null;
            }

            var json = JsonNode.Parse(File.ReadAllText(Path))?.AsObject();
            if (json?["discovery_prefix"]?.GetValue<string>() is not { } prefix || json["node_id"]?.GetValue<string>() is not { } node)
            {
                return null; // not what this application wrote
            }

            if (!Config.SettingsLoader.IsValidDiscoveryPrefix(prefix) || !System.Text.RegularExpressions.Regex.IsMatch(node, "^[a-z0-9_]{1,200}$"))
            {
                log.LogWarning("{File} holds an invalid discovery prefix or node id and is ignored; a device published earlier must be removed in Home Assistant by hand", FileName);
                return null; // never let a damaged or hand-edited record reach a topic name
            }

            return new HaPublished(prefix, node, json["control"]?.GetValue<bool>() == true,
                [.. (json["dongles"] as JsonArray ?? []).Select(d => d!.GetValue<string>())]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            log.LogDebug(ex, "the Home Assistant state file cannot be read; it is ignored");
            return null;
        }
    }

    /// <summary>
    /// Remembers what was published (best effort; written through a temporary file so a crash cannot leave half a file).
    /// </summary>
    public void Write(HaPublished published)
    {
        if (Path is null)
        {
            return;
        }

        var json = new JsonObject
        {
            ["discovery_prefix"] = published.DiscoveryPrefix, ["node_id"] = published.NodeId, ["control"] = published.Control,
            ["dongles"] = new JsonArray(published.Dongles.Select(d => (JsonNode)JsonValue.Create(d)!).ToArray()),
        };
        try
        {
            Directory.CreateDirectory(directory!);
            var temp = Path + ".tmp";
            File.WriteAllText(temp, Json.Dumps(json));
            File.Move(temp, Path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogDebug(ex, "the Home Assistant state file cannot be written");
        }
    }

    /// <summary>
    /// Forgets the remembered device (after it was removed from the broker).
    /// </summary>
    public void Delete()
    {
        try
        {
            if (Path is not null)
            {
                File.Delete(Path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogDebug(ex, "the Home Assistant state file cannot be deleted");
        }
    }
}
