// Formatting helpers for frame rows and the detail pane.

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.UI.Components;

/// <summary>
/// Turns frames into table cells.
/// </summary>
public static class FrameView
{
    /// <summary>
    /// Local wall clock time of a frame (<c>HH:mm:ss.fff</c>).
    /// </summary>
    public static string Time(JsonObject compact) =>
        compact["t"] is { } t ? DateTimeOffset.FromUnixTimeMilliseconds(Json.AsLong(t)).ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "";

    /// <summary>
    /// Who the frame belongs to: advertiser, XN297L address or access address.
    /// </summary>
    public static string Who(JsonObject c) => Text(c, "adv") is { Length: > 0 } adv ? adv : Text(c, "addr") is { Length: > 0 } addr ? addr : Text(c, "aa");

    /// <summary>
    /// Short free text: name, payload, label or event.
    /// </summary>
    public static string Info(JsonObject c) => c["k"]?.GetValue<string>() switch
    {
        "mark" => Text(c, "label"),
        "conn" => string.Join(' ', c.Where(p => p.Key is not ("seq" or "k" or "t")).Select(p => $"{p.Key}={p.Value}")),
        _ => Text(c, "name") is { Length: > 0 } name ? name : Text(c, "payload") is { Length: > 0 } payload ? payload : Text(c, "ll"),
    };

    /// <summary>
    /// CSS class of the row.
    /// </summary>
    public static string RowClass(JsonObject c) => c["k"]?.GetValue<string>() switch { "mark" => "mark", "conn" => "conn", _ => "" };

    /// <summary>
    /// Plain value of a key, empty when absent.
    /// </summary>
    public static string Text(JsonObject c, string key) => c[key] is { } v ? v.ToString() : "";

    /// <summary>
    /// Hex dump in rows of 16 bytes (offset, hex, ASCII).
    /// </summary>
    public static string HexDump(string hex)
    {
        var bytes = hex.Length % 2 == 0 && hex.All(Uri.IsHexDigit) ? Convert.FromHexString(hex) : [];
        var sb = new StringBuilder();
        for (var i = 0; i < bytes.Length; i += 16)
        {
            var row = bytes.Skip(i).Take(16).ToArray();
            sb.Append(i.ToString("X4", CultureInfo.InvariantCulture)).Append("  ")
                .Append(string.Join(' ', row.Select(b => b.ToString("X2", CultureInfo.InvariantCulture))).PadRight(47)).Append("  ")
                .Append(new string(row.Select(b => b is >= 32 and < 127 ? (char)b : '.').ToArray())).Append('\n');
        }

        return sb.ToString();
    }
}
