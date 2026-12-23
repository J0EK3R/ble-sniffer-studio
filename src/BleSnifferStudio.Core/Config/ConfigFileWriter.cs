// Writes the configuration file back when the UI saves the startup configuration.
//
// Only the changed keys are replaced; everything else in the file is kept (comments are not: the file is rewritten).
// A file the application did not write itself is copied once to <file>.orig (never overwritten, so its comments survive),
// every later save copies the previous version to <file>.bak. The generated text is parsed again and compared with the
// intended settings before the file is replaced, so a bad value can never leave an unreadable file behind. Runtime
// overrides (command line, environment) are never written because the file content, not the effective settings, is the
// starting point.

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
        return Write(path, data);
    }

    /// <summary>
    /// Saves <paramref name="initial"/> as <c>[sniffer.dongle.initial]</c> of the entry <paramref name="dongle"/> (null: the
    /// shared <c>[sniffer.initial]</c>).
    /// </summary>
    /// <returns>Path of the backup that was written, or null when the file did not exist yet.</returns>
    /// <exception cref="ConfigFileException">The file has no <c>[[sniffer.dongle]]</c> entry with that id.</exception>
    public static string? SaveInitial(string path, JsonObject initial, string? dongle)
    {
        if (dongle is null)
        {
            return SaveInitial(path, initial);
        }

        var data = File.Exists(path) ? SettingsLoader.ReadFile(path) : [];
        var entry = (data["sniffer"] as JsonObject)?["dongle"] is JsonArray list
            ? list.OfType<JsonObject>().FirstOrDefault(e => e["id"]?.ToString() == dongle)
            : null;
        if (entry is null)
        {
            throw new ConfigFileException($"the config file has no [[sniffer.dongle]] entry '{dongle}': add the dongle on the Settings page first");
        }

        entry["initial"] = initial.DeepClone();
        return Write(path, data);
    }

    /// <summary>
    /// Merges <paramref name="patch"/> (<c>{ "section": { "key": value } }</c>) into the file and writes it atomically. A
    /// <c>null</c> value removes the key (back to the default). The previous file is copied to <c>&lt;file&gt;.bak</c>
    /// first (a file the application did not write is also kept once as <c>&lt;file&gt;.orig</c>), other sections and keys are kept,
    /// comments are not (the file is rewritten). Keys of the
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

    // Marker on the first line of every file this class writes.
    private const string Marker = "# Written by ble-sniffer-studio";

    /// <summary>
    /// Path of the one-time copy of a hand-written file.
    /// </summary>
    public static string OriginalCopyPath(string path) => path + ".orig";

    /// <summary>
    /// True when <paramref name="path"/> exists, was not written by this application and has no <c>.orig</c> copy yet: the
    /// next save moves its comments there.
    /// </summary>
    public static bool NeedsOriginalCopy(string path)
    {
        if (!File.Exists(path) || File.Exists(OriginalCopyPath(path)))
        {
            return false;
        }

        using var reader = new StreamReader(path);
        return reader.ReadLine()?.StartsWith(Marker, StringComparison.Ordinal) != true;
    }

    // Verify the text, keep the copies, then atomic write (temp file + move); returns the backup path.
    private static string? Write(string path, JsonObject data)
    {
        var text = ToToml(data);
        Verify(text, data); // before anything on disk changes
        string? backup = null;
        if (File.Exists(path))
        {
            if (NeedsOriginalCopy(path))
            {
                File.Copy(path, OriginalCopyPath(path), false); // once, never overwritten
            }

            backup = path + ".bak";
            File.Copy(path, backup, true);
        }

        var full = Path.GetFullPath(path);
        PrivateFiles.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        File.Move(temp, full, true);
        return backup;
    }

    // The numeric value of a JSON value, or null for other kinds.
    private static double? Number(JsonValue v) =>
        v.TryGetValue<long>(out var l) ? l : v.TryGetValue<double>(out var d) ? d : v.TryGetValue<int>(out var i) ? i : null;

    // The generated text must parse and mean exactly what was intended.
    private static void Verify(string text, JsonObject intended)
    {
        JsonObject parsed;
        try
        {
            parsed = SettingsLoader.ParseText(text, "the new settings");
        }
        catch (ConfigFileException ex)
        {
            throw new ConfigFileException($"a value cannot be written to the config file ({ex.Message}); the file was not changed");
        }

        if (!Same(parsed, intended))
        {
            throw new ConfigFileException("a value does not survive being written to the config file; the file was not changed");
        }
    }

    // Structural equality; numbers compare by value (5 and 5.0 are the same setting).
    private static bool Same(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (JsonObject x, JsonObject y) => x.Count == y.Count && x.All(p => y.ContainsKey(p.Key) && Same(p.Value, y[p.Key])),
        (JsonArray x, JsonArray y) => x.Count == y.Count && x.Zip(y).All(p => Same(p.First, p.Second)),
        (JsonValue x, JsonValue y) when Number(x) is { } nx && Number(y) is { } ny => nx == ny,
        (JsonValue x, JsonValue y) => x.ToJsonString() == y.ToJsonString(),
        _ => false,
    };

    /// <summary>
    /// TOML text of a JSON object: scalars first, then sub tables as <c>[a.b]</c> sections.
    /// </summary>
    public static string ToToml(JsonObject root)
    {
        var sb = new StringBuilder("# Written by ble-sniffer-studio (comments of an earlier version are not kept; see the .orig and .bak files).\n");
        WriteTable(sb, root, "");
        return sb.ToString();
    }

    // True for a non-empty array whose items are all tables: written as [[name]] entries, not as an inline value.
    private static bool IsTableArray(JsonNode? node) => node is JsonArray { Count: > 0 } array && array.All(i => i is JsonObject);

    private static void WriteTable(StringBuilder sb, JsonObject table, string prefix)
    {
        foreach (var (key, value) in table.Where(p => p.Value is not null and not JsonObject && !IsTableArray(p.Value)))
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

        foreach (var (key, value) in table.Where(p => IsTableArray(p.Value)))
        {
            var name = prefix.Length == 0 ? Key(key) : prefix + "." + Key(key);
            foreach (var item in (JsonArray)value!)
            {
                sb.Append("\n[[").Append(name).Append("]]\n");
                WriteTable(sb, (JsonObject)item!, name);
            }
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
                _ when c < 0x20 || c == 0x7F => $"\\u{(int)c:X4}", _ => c.ToString(),
            });
        }

        return sb.Append('"').ToString();
    }
}
