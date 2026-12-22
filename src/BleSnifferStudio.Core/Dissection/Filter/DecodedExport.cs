// Export of the decoded packet list to a file: JSON Lines, plain text (like a protocol analyzer's packet list) or CSV.

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Model;
using BleSnifferStudio.Recording;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Writes decoded frames (summary line per frame) to a new file in the recordings folder.
/// </summary>
public static class DecodedExport
{
    /// <summary>
    /// Export formats.
    /// </summary>
    public static readonly string[] Formats = ["jsonl", "text", "csv"];

    /// <summary>
    /// Upper bound of exported frames.
    /// </summary>
    public const int MaxFrames = 1_000_000;

    /// <summary>
    /// Scans the buffer and writes the matching frames; the file name follows the recording name rules.
    /// </summary>
    /// <returns>An object with the file name, path, count and whether the scan was cut short.</returns>
    public static JsonObject Write(ISnifferEngine engine, IDissectionSource source, IClock clock, string name, string format, DisplayFilter? display,
        JsonNode? filter, long since, int limit, int maxScan, CancellationToken ct = default)
    {
        if (!Formats.Contains(format))
        {
            throw new RecordingException("format must be 'jsonl', 'text' or 'csv'");
        }

        if (limit is < 1 or > MaxFrames || maxScan is < 1 or > MaxFrames)
        {
            throw new RecordingException($"limit and max_scan must be between 1 and {MaxFrames}");
        }

        var (path, stream) = RecordingFiles.Create(engine.RecordDir, name, format, clock);
        ScanResult scan;
        using (stream)
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            if (format == "csv")
            {
                writer.WriteLine("seq,time,dir,proto,summary,flags");
            }

            scan = DecodedQuery.Scan(engine, source, display, filter, since, maxScan, (frame, tree) =>
            {
                writer.WriteLine(Line(format, frame, tree));
                return true;
            }, ct);
        }

        return new JsonObject
        {
            ["file"] = Path.GetFileName(path), ["path"] = path, ["format"] = format, ["frames"] = scan.Matched, ["scanned"] = scan.Scanned,
            ["next_seq"] = scan.NextSeq, ["truncated"] = scan.Truncated,
        };
    }

    // One output line (no line breaks inside).
    internal static string Line(string format, Frame frame, DissectedFrame tree)
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds(frame.TMs).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var dir = frame.Decoded.Str("dir") ?? "";
        var summary = tree.Summary.ReplaceLineEndings(" ");
        var doubts = DissectionJson.Doubts(tree.Flags); // uncertain content stays marked in every format
        return format switch
        {
            "jsonl" => Jsonl(frame, time, dir, tree, summary, doubts),
            "text" => $"{frame.Seq,8} {time} {(dir.Length > 0 ? dir : "    ")} {summary}" + (doubts.Length > 0 ? $"  [{string.Join(' ', doubts)}]" : ""),
            _ => $"{frame.Seq},{time},{dir},{Csv(tree.Protocol)},{Csv(summary)},{string.Join(' ', doubts)}",
        };
    }

    private static string Jsonl(Frame frame, string time, string dir, DissectedFrame tree, string summary, string[] doubts)
    {
        var json = new JsonObject
        {
            ["seq"] = frame.Seq, ["time"] = time, ["kind"] = frame.Kind, ["dir"] = dir, ["proto"] = tree.Protocol, ["summary"] = summary,
        };
        if (doubts.Length > 0)
        {
            json["flags"] = new JsonArray([.. doubts.Select(d => (JsonNode?)JsonValue.Create(d))]);
        }

        return json.ToJsonString();
    }

    // Quotes a CSV cell; a leading formula character is neutralised so spreadsheets do not run it.
    private static string Csv(string text)
    {
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@')
        {
            text = "'" + text;
        }

        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
