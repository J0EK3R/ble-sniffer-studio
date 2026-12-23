// Builds the one Home Assistant "device discovery" document of the sniffer (dev + o + cmps, Home Assistant 2024.11 or newer).

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Mqtt.HomeAssistant;

/// <summary>
/// The discovery document: one retained message on <c>&lt;discovery prefix&gt;/device/&lt;node id&gt;/config</c> that
/// describes the device and all its entities, so creating and removing the device is one message. The abbreviations of
/// the mandatory structure (<c>dev</c>, <c>o</c>, <c>cmps</c>, <c>p</c>) come from the Home Assistant documentation;
/// the options of each entity use their full names. Every entity reads the one JSON state topic through a value template.
/// There is exactly one entity set per setting: with control off read-only binary sensors, with control on switches
/// (and the recording name), never both. Single frames are never entities.
/// </summary>
internal static class HaDiscovery
{
    private const string ProjectUrl = "https://github.com/J0EK3R/ble-sniffer-studio";

    // The pattern of the recording name: the rule of the recorder, or empty (= automatic name). Matches the whole text.
    private const string NamePattern = "^[A-Za-z0-9_-][A-Za-z0-9._-]{0,63}$|^$";

    /// <summary>
    /// Builds the document of the identity.
    /// </summary>
    /// <param name="id">Names and topics.</param>
    /// <param name="control">True: switches and the recording name; false: read-only binary sensors.</param>
    /// <param name="version">Application version.</param>
    public static string Build(HaIdentity id, bool control, string version)
    {
        var components = new JsonObject();
        var multi = id.DongleIds.Count > 0;
        Add(components, id, Connected(id, "connected", multi ? "All dongles connected" : "Dongle connected", "connected"));
        if (!multi)
        {
            Add(components, id, Sensor(id, "mode", "Mode", "value_json.mode", icon: "mdi:radio-tower"));
        }

        Add(components, id, Sensor(id, "fps", "Frames per second", "value_json.fps", icon: "mdi:pulse", unit: "frames/s", stateClass: "measurement"));
        Add(components, id, Sensor(id, "crc_errors", "CRC errors", "value_json.crc_errors", stateClass: "total_increasing", category: "diagnostic"));
        if (!multi)
        {
            Add(components, id, Sensor(id, "following", "Followed device", "value_json.following"));
        }

        Add(components, id, Sensor(id, "version", "App version", "value_json.version", category: "diagnostic"));
        if (control)
        {
            Add(components, id, Switch(id, "capture", "Capture", "capturing", id.CaptureSetTopic));
            Add(components, id, Switch(id, "recording", "Recording", "recording", id.RecordSetTopic));
            Add(components, id, RecordingName(id));
        }
        else
        {
            Add(components, id, Running(id, "capturing", "Capturing", "capturing"));
            Add(components, id, Running(id, "recording_active", "Recording", "recording"));
        }

        foreach (var dongle in id.DongleIds)
        {
            AddDongle(components, id, dongle, control);
        }

        var root = new JsonObject
        {
            ["dev"] = new JsonObject
            {
                ["ids"] = new JsonArray(id.NodeId), ["name"] = id.DeviceName, ["mf"] = "ble-sniffer-studio",
                ["mdl"] = "BLE / 2.4 GHz sniffer", ["sw"] = version,
            },
            ["o"] = new JsonObject { ["name"] = StudioInfo.Name, ["sw"] = version, ["url"] = ProjectUrl },
            ["qos"] = 1,
            ["cmps"] = components,
        };
        return Json.Dumps(root);
    }

    // Template that turns a boolean of the state message into ON / OFF.
    private static string OnOff(string path) => "{{ 'ON' if value_json." + path + " else 'OFF' }}";

    // Adds a finished component under its object id (taken from the unique id).
    private static void Add(JsonObject components, HaIdentity id, JsonObject component)
    {
        var objectId = component["unique_id"]!.GetValue<string>()[(id.NodeId.Length + 1)..];
        components[objectId] = component;
    }

    // The entities of one dongle (several dongles only).
    private static void AddDongle(JsonObject components, HaIdentity id, string dongle, bool control)
    {
        var suffix = id.DongleSuffixes[dongle];
        var key = $"value_json.dongles['{dongle}']"; // ids contain only [a-z0-9_-], so the quoted form is always valid
        var name = $"Dongle {dongle}";
        Add(components, id, Connected(id, $"connected_{suffix}", $"{name} connected", $"dongles['{dongle}'].connected"));
        Add(components, id, Sensor(id, $"mode_{suffix}", $"{name} mode", $"{key}.mode", icon: "mdi:radio-tower", dongle: dongle));
        Add(components, id, Sensor(id, $"fps_{suffix}", $"{name} frames per second", $"{key}.fps", icon: "mdi:pulse", unit: "frames/s", stateClass: "measurement", dongle: dongle));
        Add(components, id, Sensor(id, $"crc_errors_{suffix}", $"{name} CRC errors", $"{key}.crc_errors", stateClass: "total_increasing", category: "diagnostic", dongle: dongle));
        Add(components, id, Sensor(id, $"following_{suffix}", $"{name} followed device", $"{key}.following", dongle: dongle));
        if (control)
        {
            Add(components, id, Switch(id, $"capture_{suffix}", $"{name} capture", $"dongles['{dongle}'].capturing", id.DongleCaptureSetTopic(dongle), dongle));
        }
        else
        {
            Add(components, id, Running(id, $"capturing_{suffix}", $"{name} capturing", $"dongles['{dongle}'].capturing", dongle));
        }
    }

    // Start of every component: platform, unique id, name, state topic.
    private static JsonObject Start(HaIdentity id, string platform, string objectId, string name) => new()
    {
        ["p"] = platform, ["unique_id"] = id.UniqueId(objectId), ["name"] = name,
    };

    // Availability of the application; entities of one dongle are also unavailable while that dongle's link is down.
    private static void Availability(JsonObject component, HaIdentity id, string? dongle)
    {
        if (dongle is null)
        {
            component["availability_topic"] = id.AvailabilityTopic;
            component["payload_available"] = "online";
            component["payload_not_available"] = "offline";
            return;
        }

        component["availability"] = new JsonArray(
            new JsonObject { ["topic"] = id.AvailabilityTopic, ["payload_available"] = "online", ["payload_not_available"] = "offline" },
            new JsonObject { ["topic"] = id.DongleAvailabilityTopic(dongle), ["payload_available"] = "online", ["payload_not_available"] = "offline" });
        component["availability_mode"] = "all";
    }

    // A binary sensor with the device class "connectivity". It stays available (shows OFF) while its dongle is down.
    private static JsonObject Connected(HaIdentity id, string objectId, string name, string path)
    {
        var component = Start(id, "binary_sensor", objectId, name);
        component["state_topic"] = id.StateTopic;
        component["value_template"] = OnOff(path);
        component["payload_on"] = "ON";
        component["payload_off"] = "OFF";
        component["device_class"] = "connectivity";
        Availability(component, id, null);
        return component;
    }

    // A read-only binary sensor with the device class "running" (control off).
    private static JsonObject Running(HaIdentity id, string objectId, string name, string path, string? dongle = null)
    {
        var component = Start(id, "binary_sensor", objectId, name);
        component["state_topic"] = id.StateTopic;
        component["value_template"] = OnOff(path);
        component["payload_on"] = "ON";
        component["payload_off"] = "OFF";
        component["device_class"] = "running";
        Availability(component, id, dongle);
        return component;
    }

    // A sensor that shows one value of the state message.
    private static JsonObject Sensor(HaIdentity id, string objectId, string name, string path, string? icon = null, string? unit = null,
        string? stateClass = null, string? category = null, string? dongle = null)
    {
        var component = Start(id, "sensor", objectId, name);
        component["state_topic"] = id.StateTopic;
        component["value_template"] = "{{ " + path + " }}";
        if (unit is not null)
        {
            component["unit_of_measurement"] = unit;
        }

        if (stateClass is not null)
        {
            component["state_class"] = stateClass;
        }

        if (icon is not null)
        {
            component["icon"] = icon;
        }

        if (category is not null)
        {
            component["entity_category"] = category;
        }

        Availability(component, id, dongle);
        return component;
    }

    // A switch (control on): state from the state topic, commands ON / OFF to the command topic, never retained.
    private static JsonObject Switch(HaIdentity id, string objectId, string name, string path, string commandTopic, string? dongle = null)
    {
        var component = Start(id, "switch", objectId, name);
        component["state_topic"] = id.StateTopic;
        component["value_template"] = OnOff(path);
        component["state_on"] = "ON";
        component["state_off"] = "OFF";
        component["command_topic"] = commandTopic;
        component["payload_on"] = "ON";
        component["payload_off"] = "OFF";
        component["retain"] = false;
        Availability(component, id, dongle);
        return component;
    }

    // The text entity for the recording name (control on).
    private static JsonObject RecordingName(HaIdentity id)
    {
        var component = Start(id, "text", "recording_name", "Recording name");
        component["state_topic"] = id.StateTopic;
        component["value_template"] = "{{ value_json.recording_name }}";
        component["command_topic"] = id.RecordNameSetTopic;
        component["min"] = 0;
        component["max"] = 64;
        component["pattern"] = NamePattern;
        component["mode"] = "text";
        component["entity_category"] = "config";
        component["retain"] = false;
        Availability(component, id, null);
        return component;
    }
}
