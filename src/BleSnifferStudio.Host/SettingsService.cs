// Reads, validates and saves the settings of the Settings page, and applies what can be applied without a restart.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.UI;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// Implements <see cref="ISettingsAccess"/>. The config file stays the source of truth: a save merges the changed keys into
/// it (with a backup), a view shows what the file says unless the command line or the environment overrides a value.
/// </summary>
public sealed class SettingsService(Settings live, string configPath, SnifferEngine engine, ILogger log) : ISettingsAccess
{
    private static readonly string[] Loopback = ["127.0.0.1", "localhost", "::1"];

    private readonly object _lock = new();
    private readonly HashSet<string> _restartPending = [];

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
                [.. SettingsCatalog.Fields.Select(f => ViewOf(f, data, file))]);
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
            var (data, file) = ReadCurrent();
            try
            {
                (patch, changed) = BuildPatch(values, data, file);
            }
            catch (FormatException ex)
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new SaveOutcome(false, $"cannot write {Path.GetFullPath(configPath)}: {ex.Message}", []);
            }

            foreach (var field in changed.Where(f => f.Apply == ApplyMode.Restart))
            {
                _restartPending.Add(field.Id);
            }
        }

        var reconnect = changed.Any(f => f.Id is "sniffer.port" or "sniffer.usb_ids");
        if (reconnect)
        {
            await ApplyDongleAsync();
        }

        log.LogInformation("settings saved: {Keys}", string.Join(", ", changed.Select(f => f.Id))); // keys only, never values
        var restart = changed.Where(f => f.Apply == ApplyMode.Restart).Select(f => f.Id).ToList();
        var message = $"Saved to {Path.GetFullPath(configPath)}" + (backup is null ? " (new file)." : $"; the previous file is kept as {backup}.")
            + (restart.Count > 0 ? " Restart to apply: " + string.Join(", ", restart) + "." : " Applied at once.");
        return new SaveOutcome(true, message, restart);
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
        var pending = _restartPending.Contains(field.Id);
        var overridden = effective != saved && !pending;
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
