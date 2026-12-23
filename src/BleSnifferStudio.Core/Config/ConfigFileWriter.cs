// Writes the configuration file back when the UI saves the startup configuration.
//
// Only [sniffer.initial] is replaced; everything else in the file is kept (comments are not: the file is rewritten).
// The previous file is copied to <file>.bak first, so a mistake can always be undone. Runtime overrides (command line,
// environment) are never written because the file content, not the effective settings, is the starting point.

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Config;

/// <summary>
/// Rewrites a TOML config file with a new <c>[sniffer.initial]</c> table.
/// </summary>
public static class ConfigFileWriter
{
    /// <summary>
    /// Saves <paramref name="initial"/> as <c>[sniffer.initial]</c> in <paramref name="path"/>.
    /// </summary>
    /// <returns>Path of the backup that was written, or null when the file did not exist yet.</returns>
    public static string? SaveInitial(string path, JsonObject initial)
    {
        var data = File.Exists(path) ? SettingsLoader.ReadFile(path) : [];
        var sniffer = data["sniffer"] as JsonObject ?? [];
        sniffer["initial"] = initial.DeepClone();
        data["sniffer"] = sniffer;
        string? backup = null;
        if (File.Exists(path))
        {
            backup = path + ".bak";
            File.Copy(path, backup, true);
        }

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, ToToml(data), new UTF8Encoding(false));
        return backup;
    }

    /// <summary>
    /// Merges <paramref name="patch"/> (<c>{ "section": { "key": value } }</c>) into the file and writes it atomically. A
    /// <c>null</c> value removes the key (back to the default). The previous file is copied to <c>&lt;file&gt;.bak</c>
    /// first, other sections and keys are kept, comments are not (the file is rewritten). Keys of the
    /// <c>[mqtt.limits]</c> table are written there. Secrets are never written: a <c>token</c> or <c>password</c> key throws.
    /// </summary>
    /// <returns>Path of the backup, or null when the file did not exist yet (it and its folder are created).</returns>
    public static string? SaveSections(string path, JsonObject patch) =>
        Write(path, Merge(File.Exists(path) ? SettingsLoader.ReadFile(path) : [], patch));

    /// <summary>
    /// The result of <see cref="SaveSections"/> without writing anything (the Settings page validates it first).
    /// </summary>
    public static JsonObject Merge(JsonObject current, JsonObject patch)
    {
        var data = (JsonObject)current.DeepClone();
        foreach (var (section, node) in patch)
        {
            var table = data[section] as JsonObject ?? [];
            foreach (var (key, value) in (JsonObject)node!)
            {
                if (key is "token" or "password")
                {
                    throw new ArgumentException($"[{section}] {key} is a secret and is never written to the config file");
                }

                var target = section == "mqtt" && SettingsCatalog.MqttLimitKeys.Contains(key) ? LimitsTable(table) : table;
                Set(target, key, value?.DeepClone());
                if (target != table)
                {
                    table.Remove(key); // the flat spelling of the same key must not shadow or repeat the table entry
                }
            }

            if (table["limits"] is JsonObject { Count: 0 })
            {
                table.Remove("limits");
            }

            if (table.Count == 0)
            {
                data.Remove(section);
            }
            else
            {
                data[section] = table;
            }
        }

        return data;
    }

    // The [mqtt.limits] table of an [mqtt] table (created when missing).
    private static JsonObject LimitsTable(JsonObject mqtt)
    {
        if (mqtt["limits"] is not JsonObject limits)
        {
            mqtt["limits"] = limits = [];
        }

        return limits;
    }

    // Sets or (null) removes a key.
    private static void Set(JsonObject table, string key, JsonNode? value)
    {
        if (value is null)
        {
            table.Remove(key);
        }
        else
        {
            table[key] = value;
        }
    }

    // Backup, then atomic write (temp file + move); returns the backup path.
    private static string? Write(string path, JsonObject data)
    {
        string? backup = null;
        if (File.Exists(path))
        {
            backup = path + ".bak";
            File.Copy(path, backup, true);
        }

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp";
        File.WriteAllText(temp, ToToml(data), new UTF8Encoding(false));
        File.Move(temp, full, true);
        return backup;
    }

    /// <summary>
    /// TOML text of a JSON object: scalars first, then sub tables as <c>[a.b]</c> sections.
    /// </summary>
    public static string ToToml(JsonObject root)
    {
        var sb = new StringBuilder("# Written by ble-sniffer-studio (comments of an earlier version are not kept; see the .bak file).\n");
        WriteTable(sb, root, "");
        return sb.ToString();
    }

    private static void WriteTable(StringBuilder sb, JsonObject table, string prefix)
    {
        foreach (var (key, value) in table.Where(p => p.Value is not null and not JsonObject))
        {
            sb.Append(Key(key)).Append(" = ").Append(Value(value!)).Append('\n');
        }

        foreach (var (key, value) in table.Where(p => p.Value is JsonObject))
        {
            var name = prefix.Length == 0 ? Key(key) : prefix + "." + Key(key);
            var child = (JsonObject)value!;
            sb.Append("\n[").Append(name).Append("]\n");
            WriteTable(sb, child, name);
        }
    }

    private static string Key(string key) => key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? key : Quote(key);

    private static string Value(JsonNode node) => node switch
    {
        JsonArray array => "[" + string.Join(", ", array.Select(n => n is null ? "\"\"" : Value(n))) + "]",
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        JsonValue v when v.TryGetValue<string>(out var s) => Quote(s),
        JsonValue v => Convert.ToString(v.GetValue<object>(), CultureInfo.InvariantCulture) ?? "0",
        _ => Quote(node.ToJsonString()),
    };

    // Basic string with the escapes TOML requires.
    private static string Quote(string text)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '"' => "\\\"", '\\' => "\\\\", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
                _ when c < 0x20 => $"\\u{(int)c:X4}", _ => c.ToString(),
            });
        }

        return sb.Append('"').ToString();
    }
}
