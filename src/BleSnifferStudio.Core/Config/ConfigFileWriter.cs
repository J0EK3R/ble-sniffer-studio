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
