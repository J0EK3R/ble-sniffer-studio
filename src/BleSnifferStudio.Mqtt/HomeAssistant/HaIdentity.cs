// Names of everything the Home Assistant integration publishes or listens to: node id, unique ids, topics.

using System.Text;
using BleSnifferStudio.Config;

namespace BleSnifferStudio.Mqtt.HomeAssistant;

/// <summary>
/// The identity of this application as one Home Assistant device, derived only from <c>[mqtt] prefix</c>, <c>id</c> and
/// the discovery prefix. Nothing random is stored, so the ids are the same after every restart and differ between two
/// PCs that use different <c>id</c> values.
/// </summary>
internal sealed class HaIdentity
{
    /// <summary>
    /// Builds the identity of the given settings and dongle ids.
    /// </summary>
    /// <param name="settings">The <c>[mqtt]</c> settings (already validated and normalised by the loader).</param>
    /// <param name="baseTopic">Base topic <c>&lt;prefix&gt;/&lt;id&gt;</c> of all other topics.</param>
    /// <param name="dongleIds">Ids of the configured dongles when several are configured; empty for a single dongle.</param>
    public HaIdentity(MqttSettings settings, string baseTopic, IReadOnlyList<string> dongleIds)
    {
        Base = baseTopic;
        DiscoveryPrefix = settings.HaDiscoveryPrefix;
        NodeId = NodeIdOf(settings.Prefix, settings.Id);
        DeviceName = settings.HaDeviceName.Length > 0 ? settings.HaDeviceName : $"BLE Sniffer {settings.Id}";
        DongleIds = dongleIds;
        DongleSuffixes = Suffixes(dongleIds);
    }

    /// <summary>Base topic of the application (<c>&lt;prefix&gt;/&lt;id&gt;</c>).</summary>
    public string Base { get; }

    /// <summary>Discovery prefix of Home Assistant.</summary>
    public string DiscoveryPrefix { get; }

    /// <summary>Node id: lower case letters, digits and underscore only.</summary>
    public string NodeId { get; }

    /// <summary>Name of the device in Home Assistant.</summary>
    public string DeviceName { get; }

    /// <summary>Dongle ids (several dongles only), in configuration order.</summary>
    public IReadOnlyList<string> DongleIds { get; }

    /// <summary>Object id suffix of every dongle id (the id with every character outside <c>[a-z0-9_]</c> replaced), unique per dongle.</summary>
    public IReadOnlyDictionary<string, string> DongleSuffixes { get; }

    /// <summary>Retained discovery document of the device.</summary>
    public string ConfigTopic => ConfigTopicOf(DiscoveryPrefix, NodeId);

    /// <summary>Retained state of all entities (one JSON message).</summary>
    public string StateTopic => $"{Base}/ha/state";

    /// <summary>Result of the last executed command (not retained).</summary>
    public string ResultTopic => $"{Base}/ha/result";

    /// <summary>Availability of the application (the existing last will topic).</summary>
    public string AvailabilityTopic => $"{Base}/availability";

    /// <summary>Birth message of Home Assistant.</summary>
    public string BirthTopic => $"{DiscoveryPrefix}/status";

    /// <summary>Command topic of the capture switch (all dongles).</summary>
    public string CaptureSetTopic => $"{Base}/ha/capture/set";

    /// <summary>Command topic of the recording switch.</summary>
    public string RecordSetTopic => $"{Base}/ha/record/set";

    /// <summary>Command topic of the recording name.</summary>
    public string RecordNameSetTopic => $"{Base}/ha/record_name/set";

    /// <summary>Command topic of the capture switch of one dongle (several dongles only).</summary>
    public string DongleCaptureSetTopic(string dongleId) => $"{Base}/ha/{dongleId}/capture/set";

    /// <summary>Availability topic of one dongle (published by the dongle status code).</summary>
    public string DongleAvailabilityTopic(string dongleId) => MqttTopics.DongleAvailabilityTopic(Base, dongleId);

    /// <summary>Unique id of an entity: node id and object id.</summary>
    public string UniqueId(string objectId) => $"{NodeId}_{objectId}";

    /// <summary>
    /// Config topic of a device: <c>&lt;discovery prefix&gt;/device/&lt;node id&gt;/config</c>.
    /// </summary>
    public static string ConfigTopicOf(string discoveryPrefix, string nodeId) => $"{discoveryPrefix}/device/{nodeId}/config";

    /// <summary>
    /// Node id of a topic prefix and id: lower case, every character outside <c>[a-z0-9_]</c> becomes <c>_</c>.
    /// </summary>
    public static string NodeIdOf(string prefix, string id) => Sanitise($"{prefix}_{id}");

    // Lower-cases and replaces everything outside [a-z0-9_]; the result is safe in an MQTT topic level and a unique id.
    private static string Sanitise(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            builder.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' ? c : '_');
        }

        return builder.ToString();
    }

    // Suffixes of the dongle ids: sanitised, and numbered when two different ids would collapse to the same text.
    private static Dictionary<string, string> Suffixes(IReadOnlyList<string> ids)
    {
        var result = new Dictionary<string, string>();
        var used = new HashSet<string>();
        foreach (var id in ids)
        {
            var suffix = Sanitise(id);
            for (var n = 2; !used.Add(suffix); n++)
            {
                suffix = $"{Sanitise(id)}_{n}";
            }

            result[id] = suffix;
        }

        return result;
    }
}
