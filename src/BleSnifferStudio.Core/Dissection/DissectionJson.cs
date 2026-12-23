// JSON form of a field tree for MCP answers: nested objects with short keys, bounded in depth, nodes and text.
//
// Keys: l label, a filter name, v value, d display text, r byte range [buffer, offset, length], m bit mask,
// f flags, c children. Byte values are shown as hex, at most MaxValueBytes bytes (the true length goes to "n").

using System.Text.Json.Nodes;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Converts dissection results to JSON.
/// </summary>
public static class DissectionJson
{
    /// <summary>
    /// Longest byte value shown in hex.
    /// </summary>
    public const int MaxValueBytes = 64;

    /// <summary>
    /// The result as a JSON object: summary, protocol, buffers and the (bounded) tree.
    /// </summary>
    public static JsonObject ToJson(DissectedFrame frame, int maxDepth, int maxNodes)
    {
        var budget = maxNodes;
        var truncated = false;
        var roots = new JsonArray();
        foreach (var node in frame.Roots)
        {
            if (budget <= 0)
            {
                truncated = true;
                break;
            }

            roots.Add(Node(node, 1, maxDepth, ref budget, ref truncated));
        }

        var buffers = new JsonArray(new JsonObject { ["i"] = 0, ["name"] = "frame", ["n"] = frame.Data.Length });
        for (var i = 0; i < frame.Buffers.Count; i++)
        {
            buffers.Add(new JsonObject { ["i"] = i + 1, ["name"] = frame.Buffers[i].Name, ["n"] = frame.Buffers[i].Bytes.Length });
        }

        return new JsonObject
        {
            ["seq"] = frame.Seq, ["summary"] = frame.Summary, ["protocol"] = frame.Protocol, ["flags"] = FlagNames(frame.Flags), ["buffers"] = buffers,
            ["nodes"] = frame.NodeCount, ["truncated"] = truncated || frame.Limited, ["tree"] = roots,
        };
    }

    private static JsonObject Node(FieldNode node, int depth, int maxDepth, ref int budget, ref bool truncated)
    {
        budget--;
        var json = new JsonObject { ["l"] = node.Label };
        if (node.Abbrev is not null)
        {
            json["a"] = node.Abbrev;
        }

        if (!node.Value.IsNone)
        {
            if (node.Value.Type == FieldType.Bytes)
            {
                var bytes = node.Value.Bytes.Span;
                json["v"] = Convert.ToHexString(bytes[..Math.Min(bytes.Length, MaxValueBytes)]);
                json["n"] = bytes.Length;
            }
            else if (node.Value.Type is FieldType.UInt or FieldType.Bool)
            {
                json["v"] = node.Value.Number;
            }
            else if (node.Value.Type == FieldType.Int)
            {
                json["v"] = (long)node.Value.Number;
            }
            else
            {
                json["v"] = node.Value.ToString();
            }
        }

        if (node.Display is not null && node.Display.Length <= 300)
        {
            json["d"] = node.Display;
        }

        if (node.Range is { } r)
        {
            json["r"] = new JsonArray(r.Buffer, r.Offset, r.Length);
        }

        if (node.Mask != 0)
        {
            json["m"] = node.Mask;
        }

        if (node.Flags != NodeFlags.None)
        {
            json["f"] = FlagNames(node.Flags);
        }

        if (node.Children.Count > 0)
        {
            if (depth >= maxDepth)
            {
                json["more"] = node.Children.Count; // children not shown: depth limit
                truncated = true;
                return json;
            }

            var children = new JsonArray();
            foreach (var child in node.Children)
            {
                if (budget <= 0)
                {
                    truncated = true;
                    break;
                }

                children.Add(Node(child, depth + 1, maxDepth, ref budget, ref truncated));
            }

            json["c"] = children;
        }

        return json;
    }

    /// <summary>
    /// Names of the set flags, lower case.
    /// </summary>
    public static JsonArray FlagNames(NodeFlags flags)
    {
        var names = new JsonArray();
        foreach (var flag in Enum.GetValues<NodeFlags>())
        {
            if (flag != NodeFlags.None && (flags & flag) != 0)
            {
                names.Add(flag.ToString().ToLowerInvariant());
            }
        }

        return names;
    }

    /// <summary>
    /// The flags of a frame that say its content may not be certain (warning, inferred, malformed, truncated, encrypted).
    /// Summaries that leave the tree (packet list, export, MQTT) carry them so a doubtful value is never shown as certain.
    /// </summary>
    public static string[] Doubts(NodeFlags flags) =>
        [.. Enum.GetValues<NodeFlags>()
            .Where(f => f is NodeFlags.Warning or NodeFlags.Inferred or NodeFlags.Malformed or NodeFlags.Truncated or NodeFlags.Encrypted && (flags & f) != 0)
            .Select(f => f.ToString().ToLowerInvariant())];
}
