// Reads, validates and saves the settings of the Settings page, and applies what can be applied without a restart.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Mqtt;
using BleSnifferStudio.UI;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// Implements <see cref="ISettingsAccess"/>. The config file stays the source of truth: a save merges the changed keys into
/// it (with a backup), a view shows what the file says unless the command line or the environment overrides a value.
/// </summary>
public sealed class SettingsService(Settings live, string configPath, SnifferEngine engine, MqttHost mqtt, MqttConnectionSource connections, ILogger log) : ISettingsAccess
{
    private static readonly TimeSpan TestInterval = TimeSpan.FromSeconds(2); // the test connects to a user supplied host: not faster than this

    private DateTime _lastTest = DateTime.MinValue;
    private static readonly string[] Loopback = ["127.0.0.1", "localhost", "::1"];

    private readonly object _lock = new();

    // Settings whose running value differs from the file at the start: the command line or the environment forces them.
    // Fixed once, before the page changes anything, so a saved-but-not-yet-applied value is never mistaken for a forced one.
    private readonly HashSet<string> _forced = FindForced(live, configPath);

    /// <inheritdoc />
    public SettingsView View()
    {
        lock (_lock)
        {
            var (data, file) = ReadCurrent();
            var tokenFile = live.DataDir is null ? "" : new TokenStore(live.DataDir).Path;
            var reason = live.ConfigFile is not null && string.Equals(Path.GetFullPath(configPath), live.ConfigFile, StringComparison.Ordinal)
                ? live.ConfigFileReason
                : File.Exists(configPath) ? "config file of this application" : "no config file yet: it is created here when you save";
            return new SettingsView(Path.GetFullPath(configPath), File.Exists(configPath), reason, live.DataDir ?? "", live.Sniffer.RecordDir, tokenFile,
                [.. SettingsCatalog.Fields.Select(f => ViewOf(f, data, file))],
                ConfigFileWriter.NeedsOriginalCopy(configPath)
                    ? $"This file was not written by this application. Saving rewrites it without its comments; the original is kept once as {ConfigFileWriter.OriginalCopyPath(configPath)} and is never overwritten."
                    : null);
        }
    }

    /// <inheritdoc />
    public async Task<SaveOutcome> SaveAsync(IReadOnlyDictionary<string, string> values, bool acknowledgedPlainHttp)
    {
        // collect the change under the lock; the reconnect after it must not hold it
        JsonObject patch;
        List<SettingField> changed;
        string? backup;
        lock (_lock)
        {
            JsonObject data;
            Settings file;
            try
            {
                (data, file) = ReadCurrent();
                (patch, changed) = BuildPatch(values, data, file);
            }
            catch (Exception ex) when (ex is FormatException or ConfigFileException)
            {
                return new SaveOutcome(false, ex.Message, []);
            }

            if (changed.Count == 0)
            {
                return new SaveOutcome(true, "Nothing changed.", []);
            }

            if (Check(patch, data, acknowledgedPlainHttp) is { } problem)
            {
                return new SaveOutcome(false, problem, []);
            }

            try
            {
                backup = ConfigFileWriter.SaveSections(configPath, patch);
            }
            catch (ConfigFileException ex)
            {
                return new SaveOutcome(false, ex.Message, []); // the file was left untouched
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new SaveOutcome(false, $"cannot write {Path.GetFullPath(configPath)}: {ex.Message}", []);
            }
        }

        var notApplied = await ApplyChangesAsync(changed);

        log.LogInformation("settings saved: {Keys}", string.Join(", ", changed.Select(f => f.Id))); // keys only, never values
        var restart = changed.Where(f => f.Apply == ApplyMode.Restart).Select(f => f.Id).ToList();
        if (notApplied is not null)
        {
            log.LogWarning("settings saved, but not applied: {Reason}", notApplied.GetType().Name);
            return new SaveOutcome(true, $"Saved to {Path.GetFullPath(configPath)}, but not applied: {notApplied.Message}. Restart to apply.", restart);
        }

        var message = $"Saved to {Path.GetFullPath(configPath)}" + (backup is null ? " (new file)." : $"; the previous file is kept as {backup}.")
            + (restart.Count > 0 ? " Restart to apply: " + string.Join(", ", restart) + "." : " Applied at once.");
        return new SaveOutcome(true, message, restart);
    }

    // Applies the live changes; returns the failure (the file is already written) instead of throwing.
    private async Task<Exception?> ApplyChangesAsync(List<SettingField> changed)
    {
        try
        {
            if (changed.Any(f => f.Id is "sniffer.port" or "sniffer.usb_ids"))
            {
                await ApplyDongleAsync();
            }

            if (changed.Any(f => f.Section == "firmware"))
            {
                ApplyFirmware();
            }

            if (changed.Any(f => f.Section == "mqtt" || f.Id == "dissect.mqtt_decoded"))
            {
                await ApplyMqttAsync();
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ex;
        }
    }

    // The ids of the settings the running program holds differently from the file.
    private static HashSet<string> FindForced(Settings live, string configPath)
    {
        var exists = File.Exists(configPath);
        var file = SettingsLoader.Build(exists ? SettingsLoader.ReadFile(configPath) : [], exists ? configPath : null, live.DataDir ?? "");
        return [.. SettingsCatalog.Fields.Where(f => f.Get(live)?.ToJsonString() != f.Get(file)?.ToJsonString()).Select(f => f.Id)];
    }

    // The file content and the settings it describes (no environment, no command line).
    private (JsonObject Data, Settings File) ReadCurrent()
    {
        var exists = File.Exists(configPath);
        var data = exists ? SettingsLoader.ReadFile(configPath) : [];
        return (data, SettingsLoader.Build(data, exists ? configPath : null, live.DataDir ?? ""));
    }

    // One field as shown: overridden values (command line, environment) are locked and show the effective value.
    private FieldView ViewOf(SettingField field, JsonObject data, Settings file)
    {
        var effective = field.Get(live)?.ToJsonString();
        var saved = field.Get(file)?.ToJsonString();
        var overridden = _forced.Contains(field.Id);
        var pending = !overridden && effective != saved; // saved, but the running program still has the old value
        var inFile = FileHas(data, field);
        var source = overridden ? "command line or environment" : inFile ? "file" : "default";
        return new FieldView(field, Format(field, (overridden ? field.Get(live) : field.Get(file))), source, overridden, pending);
    }

    private static bool FileHas(JsonObject data, SettingField field) =>
        data[field.Section] is JsonObject table && (table.ContainsKey(field.Key) || (field.Section == "mqtt" && table["limits"] is JsonObject limits && limits.ContainsKey(field.Key)));

    // The value as text for the form.
    private static string Format(SettingField field, JsonNode? value) => value switch
    {
        null => "",
        JsonArray list => string.Join(", ", list.Select(i => i?.ToString())),
        JsonObject obj => obj.ToJsonString(),
        _ => value.GetValueKind() is System.Text.Json.JsonValueKind.True ? "true" : value.GetValueKind() is System.Text.Json.JsonValueKind.False ? "false" : value.ToString(),
    };

    // Turns the submitted texts into a patch of the changed, unlocked settings.
    private (JsonObject Patch, List<SettingField> Changed) BuildPatch(IReadOnlyDictionary<string, string> values, JsonObject data, Settings file)
    {
        var patch = new JsonObject();
        var changed = new List<SettingField>();
        foreach (var field in SettingsCatalog.Fields)
        {
            if (!values.TryGetValue(field.Id, out var text) || ViewOf(field, data, file).Locked)
            {
                continue;
            }

            var node = Parse(field, text);
            // unchanged when the value equals what the file (or the default) already gives; an empty text removes a key
            // only if the file has it
            var unchanged = node is null ? !FileHas(data, field) : Format(field, node) == Format(field, field.Get(file));
            if (unchanged)
            {
                continue;
            }

            if (patch[field.Section] is not JsonObject table)
            {
                patch[field.Section] = table = [];
            }

            table[field.Key] = node;
            changed.Add(field);
        }

        return (patch, changed);
    }

    // Text of a form field to the value written to the file (null = remove the key).
    private static JsonNode? Parse(SettingField field, string text)
    {
        text = text.Trim();
        string Fail(string expected) => $"[{field.Section}] {field.Key}: expected {expected}";
        switch (field.Kind)
        {
            case FieldKind.Bool:
                return text.Equals("true", StringComparison.OrdinalIgnoreCase) ? JsonValue.Create(true)
                    : text.Equals("false", StringComparison.OrdinalIgnoreCase) ? JsonValue.Create(false) : throw new FormatException(Fail("yes or no"));
            case FieldKind.Int:
                return long.TryParse(text, out var n) ? JsonValue.Create(n) : throw new FormatException(Fail("a whole number"));
            case FieldKind.Float:
                return double.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var d) ? JsonValue.Create(d) : throw new FormatException(Fail("a number"));
            case FieldKind.List:
                return text.Length == 0 ? null : new JsonArray(text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
            case FieldKind.Json:
                try
                {
                    return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text) is JsonObject o ? o : throw new FormatException(Fail("a JSON object"));
                }
                catch (System.Text.Json.JsonException)
                {
                    throw new FormatException(Fail("a JSON object"));
                }

            case FieldKind.Choice:
                return field.Choices!.Contains(text, StringComparer.OrdinalIgnoreCase) ? JsonValue.Create(text.ToUpperInvariant()) : throw new FormatException(Fail(string.Join(", ", field.Choices!)));
            default:
                return text.Length == 0 ? null : JsonValue.Create(text);
        }
    }

    // The same checks the loader runs, plus the rules about LAN access; null = fine.
    private string? Check(JsonObject patch, JsonObject data, bool acknowledgedPlainHttp)
    {
        try
        {
            var merged = ConfigFileWriter.Merge(data, patch);
            var result = SettingsLoader.Build(merged, File.Exists(configPath) ? configPath : null, live.DataDir ?? "");
            var wasLan = !Loopback.Contains(live.Mcp.Host);
            var willLan = !Loopback.Contains(result.Mcp.Host);
            if (willLan && result.Mcp.Enabled && live.McpToken is null)
            {
                return "A listener that is reachable from the LAN needs an access token: start without --no-auth.";
            }

            if (willLan && !wasLan && !acknowledgedPlainHttp)
            {
                return "LAN access uses plain HTTP: tick the confirmation to switch it on.";
            }
        }
        catch (ConfigFileException ex)
        {
            return ex.Message;
        }

        return null;
    }

    /// <inheritdoc />
    public MqttPasswordView MqttPassword() => new(live.MqttPasswordFromEnvironment, mqtt.HasStoredPassword, mqtt.StoredPasswordUnreadable);

    /// <inheritdoc />
    public async Task<SaveOutcome> SetMqttPasswordAsync(string? password, bool remove)
    {
        if (live.MqttPasswordFromEnvironment)
        {
            return new SaveOutcome(false, "The password comes from the environment variable " + SettingsLoader.EnvMqttPassword + "; change it there.", []);
        }

        if (!remove && string.IsNullOrEmpty(password))
        {
            return new SaveOutcome(true, "Nothing changed.", []);
        }

        try
        {
            mqtt.SetPassword(remove ? null : password);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            return new SaveOutcome(false, "The password could not be stored: " + ex.Message, []); // the message never contains the value
        }

        await ApplyMqttAsync();
        log.LogInformation("the MQTT password was {Action}", remove ? "removed" : "changed"); // never the value
        return new SaveOutcome(true, remove ? "The stored password was removed." : "The password is stored (protected for this user) and in use.", []);
    }

    /// <inheritdoc />
    public async Task<ConnectionTestResult> TestMqttAsync(IReadOnlyDictionary<string, string> values, string? typedPassword)
    {
        MqttSettings settings;
        MqttSettings saved;
        lock (_lock)
        {
            if (DateTime.UtcNow - _lastTest < TestInterval)
            {
                return new ConnectionTestResult(false, "Wait a moment before testing again.");
            }

            _lastTest = DateTime.UtcNow;
            try
            {
                var (data, file) = ReadCurrent();
                var (patch, _) = BuildPatch(values, data, file);
                var result = SettingsLoader.Build(ConfigFileWriter.Merge(data, patch), File.Exists(configPath) ? configPath : null, live.DataDir ?? "");
                settings = MqttWithLocked(result, data, file);
                saved = file.Mqtt;
            }
            catch (Exception ex) when (ex is FormatException or ConfigFileException)
            {
                return new ConnectionTestResult(false, ex.Message);
            }
        }

        if (string.IsNullOrEmpty(typedPassword) && !SameBroker(settings, saved))
        {
            // the stored password only ever goes to the broker it was saved for, never to a host typed into the form
            return new ConnectionTestResult(false, "Enter the password to test another broker, port, TLS setting or user.");
        }

        settings.Password = string.IsNullOrEmpty(typedPassword) ? mqtt.Password() : typedPassword;
        var outcome = await MqttConnectionTester.TestAsync(settings, connections.For(settings));
        return new ConnectionTestResult(outcome.Ok, outcome.Message);
    }

    // Same broker and account: the stored password may be used for it.
    private static bool SameBroker(MqttSettings a, MqttSettings b) =>
        string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port && a.Tls == b.Tls && a.Username == b.Username;

    // The MQTT settings of the file with the values the command line or the environment forces.
    private MqttSettings MqttWithLocked(Settings file, JsonObject data, Settings fileSettings)
    {
        var target = file.Mqtt;
        foreach (var field in SettingsCatalog.Fields.Where(f => f.Section == "mqtt" && ViewOf(f, data, fileSettings).Locked))
        {
            CopyMqtt(field.Key, live.Mqtt, target);
        }

        return target;
    }

    // The firmware options are read when the card is used: take the saved values into the running settings.
    private void ApplyFirmware()
    {
        lock (_lock)
        {
            var (_, file) = ReadCurrent();
            live.Firmware.Prereleases = file.Firmware.Prereleases;
            live.Firmware.CheckOnStart = file.Firmware.CheckOnStart;
        }
    }

    // Rebuilds the publisher from the file (plus forced values): MQTT changes need no restart.
    private async Task ApplyMqttAsync()
    {
        MqttSettings settings;
        lock (_lock)
        {
            var (data, file) = ReadCurrent();
            settings = MqttWithLocked(file, data, file);
            live.Dissect.MqttDecoded = file.Dissect.MqttDecoded;
        }

        await mqtt.ApplyAsync(settings);
    }

    // One key from one MQTT settings object to another.
    private static void CopyMqtt(string key, MqttSettings from, MqttSettings to)
    {
        switch (key)
        {
            case "enabled": to.Enabled = from.Enabled; break;
            case "host": to.Host = from.Host; break;
            case "port": to.Port = from.Port; break;
            case "username": to.Username = from.Username; break;
            case "tls": to.Tls = from.Tls; break;
            case "cafile": to.Cafile = from.Cafile; break;
            case "insecure": to.Insecure = from.Insecure; break;
            case "client_id": to.ClientId = from.ClientId; break;
            case "id": to.Id = from.Id; break;
            case "prefix": to.Prefix = from.Prefix; break;
            case "keepalive": to.Keepalive = from.Keepalive; break;
            case "status_interval_s": to.StatusIntervalS = from.StatusIntervalS; break;
            case "filter": to.Filter = from.Filter; break;
            case "max_per_topic_per_s": to.MaxPerTopicPerS = from.MaxPerTopicPerS; break;
            case "max_total_per_s": to.MaxTotalPerS = from.MaxTotalPerS; break;
            case "adv_dedupe_ms": to.AdvDedupeMs = from.AdvDedupeMs; break;
            case "queue_size": to.QueueSize = from.QueueSize; break;
            case "ha_discovery": to.HaDiscovery = from.HaDiscovery; break;
            case "ha_control": to.HaControl = from.HaControl; break;
            case "ha_discovery_prefix": to.HaDiscoveryPrefix = from.HaDiscoveryPrefix; break;
            case "ha_state_interval_s": to.HaStateIntervalS = from.HaStateIntervalS; break;
            case "ha_device_name": to.HaDeviceName = from.HaDeviceName; break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "unknown MQTT key");
        }
    }

    /// <inheritdoc />
    public DongleEntriesView DongleEntries()
    {
        lock (_lock)
        {
            var file = ReadCurrent().File.Sniffer;
            return new DongleEntriesView([.. file.Dongles.Select(d => new DongleEntry(d.Id, d.Label, d.Serial, d.Port, d.Enabled))], file.Dongles.Count > 0);
        }
    }

    /// <inheritdoc />
    public async Task<SaveOutcome> SaveDonglesAsync(IReadOnlyList<DongleEntry> entries)
    {
        List<string> reconnect;
        string? backup;
        bool restart;
        lock (_lock)
        {
            var (data, file) = ReadCurrent();
            var before = file.Sniffer.Dongles;
            var array = new JsonArray();
            foreach (var entry in entries)
            {
                array.Add(EntryJson(entry, data));
            }

            var patch = new JsonObject { ["sniffer"] = new JsonObject { ["dongle"] = entries.Count == 0 ? null : array } };
            try
            {
                SettingsLoader.Build(ConfigFileWriter.Merge(data, patch), File.Exists(configPath) ? configPath : null, live.DataDir ?? ""); // the loader's checks
                backup = ConfigFileWriter.SaveSections(configPath, patch);
            }
            catch (Exception ex) when (ex is ConfigFileException or ConfigException)
            {
                return new SaveOutcome(false, ex.Message, []); // nothing was written
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new SaveOutcome(false, $"cannot write {Path.GetFullPath(configPath)}: {ex.Message}", []);
            }

            // adding, removing and enabling need a restart; port, serial and label of a known entry apply at once
            var kept = entries.Where(e => before.Any(b => b.Id == e.Id)).ToList();
            restart = entries.Count != before.Count || entries.Any(e => before.FirstOrDefault(b => b.Id == e.Id) is not { } b || b.Enabled != e.Enabled);
            reconnect = [.. kept.Where(e => before.First(b => b.Id == e.Id) is var b && (b.Port, b.Serial) != (e.Port, e.Serial)).Select(e => e.Id)];
            foreach (var entry in kept)
            {
                if (live.Sniffer.Dongles.FirstOrDefault(d => d.Id == entry.Id) is { } running)
                {
                    (running.Label, running.Port, running.Serial) = (entry.Label, entry.Port, entry.Serial);
                }
            }
        }

        foreach (var id in reconnect.Where(id => engine.DongleIds.Contains(id)))
        {
            await engine.DisconnectAsync(id);
            engine.Connect(id);
        }

        log.LogInformation("dongle entries saved: {Count}", entries.Count);
        var message = $"Saved to {Path.GetFullPath(configPath)}" + (backup is null ? " (new file)." : $"; the previous file is kept as {backup}.")
            + (restart ? " Restart to apply the added, removed or enabled dongles." : " Applied at once.");
        return new SaveOutcome(true, message, restart ? ["sniffer.dongle"] : []);
    }

    // One entry as written: the form fields over the keys the page does not edit (autostart, initial) of the entry with that id.
    private static JsonObject EntryJson(DongleEntry entry, JsonObject data)
    {
        var old = (data["sniffer"] as JsonObject)?["dongle"] is JsonArray list ? list.OfType<JsonObject>().FirstOrDefault(e => e["id"]?.ToString() == entry.Id) : null;
        var json = old is null ? [] : (JsonObject)old.DeepClone();
        json["id"] = entry.Id;
        SetOrRemove(json, "label", entry.Label);
        SetOrRemove(json, "serial", entry.Serial);
        SetOrRemove(json, "port", entry.Port);
        json["enabled"] = entry.Enabled;
        return json;
    }

    private static void SetOrRemove(JsonObject json, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            json.Remove(key);
        }
        else
        {
            json[key] = value.Trim();
        }
    }

    // Port or id list changed: the engine opens the dongle again with the new selection (the selector reads the settings lazily).
    private async Task ApplyDongleAsync()
    {
        var file = ReadCurrent().File;
        live.Sniffer.Port = file.Sniffer.Port;
        live.Sniffer.UsbIds = file.Sniffer.UsbIds;
        await engine.DisconnectAsync();
        engine.Connect();
    }
}
