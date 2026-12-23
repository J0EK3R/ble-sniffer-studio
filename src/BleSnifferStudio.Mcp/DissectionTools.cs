// The read-only dissection tools: dissect_frame, get_connections, get_gatt_map.
//
// They are appended after the 16 original tools and exist only while dissection is on ([dissect] enabled). Answers
// stay below Limits.MaxResponseChars: trees are cut by node budget, lists by size, and the answer says when it did.

using System.Text.Json.Nodes;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Mcp;

/// <summary>
/// Builds the dissection tool definitions.
/// </summary>
public static class DissectionTools
{
    private const int DefaultNodes = 120;
    private const int MaxNodes = 200;
    private const int DefaultDepth = 4;
    private const int MaxDepth = 8;
    private const int MaxHexChars = 700;
    private const int MaxMapEntries = 300;

    /// <summary>
    /// The tools in listing order.
    /// </summary>
    public static IReadOnlyList<ToolDefinition> Build() =>
    [
        new("dissect_frame", "Decode one frame like a protocol analyzer: nested field tree (link layer, L2CAP, ATT / GATT, SMP) with byte " +
                             "ranges r=[buffer,offset,length] (buffer 0 = the frame bytes, 1 = reassembled L2CAP SDU) and a one line summary. " +
                             "Give `seq` of a buffered frame, or `hex` (access address first) with `dir` for data packets.",
            Tools.Schema(Tools.Props(
                ("seq", Tools.P("integer", "Sequence number of a frame in the ring buffer", Tools.Min(1))),
                ("hex", Tools.P("string", "Frame bytes as hex: access address, header, payload, CRC", ("maxLength", MaxHexChars))),
                ("dir", Tools.P("string", "Direction of a data packet given as hex: M->S or S->M", Tools.Enum("M->S", "S->M"))),
                ("tree_depth", Tools.P("integer", "Nesting levels shown (default 4)", Tools.Min(1), Tools.Max(MaxDepth))),
                ("max_nodes", Tools.P("integer", "Maximum nodes shown (default 120)", Tools.Min(1), Tools.Max(MaxNodes))))), DissectFrame),
        new("get_connections", "Connections of followed devices seen so far (newest first): addresses, parameters, state, encryption, " +
                               "frame / missed event / retransmission counters and the size of the learned GATT map.", Tools.Schema([]), GetConnections),
        new("get_gatt_map", "GATT attributes (services, characteristics with properties, descriptors) learned from the captured discovery of a " +
                            "device. `address` is the peripheral's address, the 8 digit access address of a connection, or the `peer` value " +
                            "of get_connections. Each entry says whether it was discovered, cached from an earlier connection or inferred.",
            Tools.Schema(Tools.Props(
                ("address", Tools.P("string", "Peripheral address AA:BB:CC:DD:EE:FF, access address or peer key")),
                ("limit", Tools.P("integer", "Maximum entries (default 300)", Tools.Min(1), Tools.Max(MaxMapEntries)))), "address"), GetGattMap),
        new("get_decoded_frames", "Packet list like a protocol analyzer: one summary line per frame (e.g. 'ATT Write Command 0x000C (AE3B)'), " +
                                  "filtered with a display filter such as `att.opcode == 0x12 && att.handle in {0x0010..0x0014}`, `gatt.uuid == \"ae3b\"`, " +
                                  "`proto == \"smp\"`, `malformed`, `summary contains \"Error\"`. Operators: == != < <= > >= contains startswith in, && || ! ( ). " +
                                  "Combines (AND) with `filter`. Scans at most max_scan frames after `since`; `next_seq` continues a truncated scan.",
            Tools.Schema(Tools.Props(
                ("since", Tools.P("integer", "Only frames after this seq (default 0)", Tools.Min(0))),
                ("limit", Tools.P("integer", "Maximum frames returned (default 50)", Tools.Min(1), Tools.Max(MaxDecodedLimit))),
                ("dfilter", Tools.P("string", "Display filter expression", ("maxLength", DisplayFilter.MaxLength))),
                ("filter", Tools.FilterSchema()),
                ("order", Tools.P("string", "asc (default) or desc (newest matches of the scanned range)", Tools.Enum("asc", "desc"))),
                ("max_scan", Tools.P("integer", "Maximum frames examined (default 20000)", Tools.Min(1), Tools.Max(DecodedQuery.MaxScan))))), (c, a, t) => Tools.Guard(() => GetDecodedFrames(c, a, t))),
        new("export_decoded", "Write the decoded packet list (summary per frame) of the buffer to a file in the recordings folder: " +
                              "jsonl, text (one line per frame) or csv. Same filters as get_decoded_frames.",
            Tools.Schema(Tools.Props(
                ("name", Tools.P("string", "File name stem (letters, digits, . _ -)")),
                ("format", Tools.P("string", "jsonl (default), text or csv", Tools.Enum(DecodedExport.Formats))),
                ("since", Tools.P("integer", "Only frames after this seq (default 0)", Tools.Min(0))),
                ("limit", Tools.P("integer", "Maximum frames written (default 100000)", Tools.Min(1), Tools.Max(DecodedExport.MaxFrames))),
                ("dfilter", Tools.P("string", "Display filter expression", ("maxLength", DisplayFilter.MaxLength))),
                ("filter", Tools.FilterSchema()),
                ("max_scan", Tools.P("integer", "Maximum frames examined (default 200000)", Tools.Min(1), Tools.Max(DecodedExport.MaxFrames)))), "name"), (c, a, t) => Tools.Guard(() => ExportDecoded(c, a, t))),
    ];

    private const int MaxDecodedLimit = 100;

    // Compiles the optional display filter; a bad expression becomes a tool error that names the position.
    private static DisplayFilter? Compile(IDissectionSource source, JsonObject args)
    {
        if (args["dfilter"]?.GetValue<string>() is not { Length: > 0 } text)
        {
            return null;
        }

        try
        {
            return source.CompileFilter(text);
        }
        catch (DisplayFilterException ex)
        {
            throw new ToolException("dfilter: " + ex.Message, "operators: == != < <= > >= contains startswith in && || !; text in quotes; example: att.opcode == 0x12");
        }
    }

    private static Task<JsonNode> GetDecodedFrames(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var source = Source(ctx);
        var display = Compile(source, args);
        var limit = Tools.Int(args, "limit", 50);
        var maxScan = Tools.Int(args, "max_scan", 20000);
        var since = Tools.Long(args, "since", 0);
        var newest = Tools.Str(args, "order", "asc") == "desc";
        if (newest)
        {
            ctx.Engine.GetFrameWindow(long.MaxValue - 1, 1, out var last); // only the newest sequence number is needed
            since = Math.Max(since, last - maxScan);
        }

        var rows = new List<JsonObject>();
        var scan = DecodedQuery.Scan(ctx.Engine, source, display, Tools.Take(args, "filter"), since, maxScan, (frame, tree) =>
        {
            var row = new JsonObject { ["seq"] = frame.Seq, ["t"] = frame.TMs, ["k"] = frame.Kind, ["proto"] = tree.Protocol, ["summary"] = Cap(tree.Summary) };
            if (DissectionJson.Doubts(tree.Flags) is { Length: > 0 } doubts)
            {
                row["flags"] = new JsonArray([.. doubts.Select(d => (JsonNode?)JsonValue.Create(d))]); // doubtful content stays marked
            }

            rows.Add(row);
            if (newest && rows.Count > limit)
            {
                rows.RemoveAt(0); // keep the newest matches
            }

            return newest || rows.Count < limit;
        }, ct);
        if (newest)
        {
            rows.Reverse();
        }

        var list = new JsonArray(rows.Select(r => (JsonNode)r).ToArray());
        var answer = new JsonObject
        {
            ["count"] = list.Count, ["scanned"] = scan.Scanned, ["truncated"] = scan.Truncated, ["next_seq"] = scan.NextSeq, ["last_seq"] = scan.LastSeq,
            ["frames"] = list,
        };
        while (list.Count > 1 && Json.Dumps(answer).Length > ctx.Limits.MaxResponseChars)
        {
            list.RemoveAt(list.Count - 1);
            answer["count"] = list.Count;
            answer["truncated"] = true;
            answer["next_seq"] = list.Count > 0 ? list[^1]!["seq"]!.DeepClone() : answer["next_seq"];
        }

        return Task.FromResult<JsonNode>(answer);
    }

    // Summaries are short by construction; the cap protects the answer size against a misbehaving dissector.
    private static string Cap(string text) => text.Length <= 200 ? text : text[..200];

    private static Task<JsonNode> ExportDecoded(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var source = Source(ctx);
        var display = Compile(source, args);
        var result = DecodedExport.Write(ctx.Engine, source, SystemClock.Instance, args["name"]!.GetValue<string>(), Tools.Str(args, "format", "jsonl"), display,
            Tools.Take(args, "filter"), Tools.Long(args, "since", 0), Tools.Int(args, "limit", 100_000), Tools.Int(args, "max_scan", 200_000), ct);
        return Task.FromResult<JsonNode>(result);
    }

    private static IDissectionSource Source(ToolContext ctx) =>
        ctx.Engine.Dissection ?? throw new ToolException("dissection is switched off ([dissect] enabled = false)");

    // ------------------------------------------------------------------ dissect_frame

    private static Task<JsonNode> DissectFrame(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var source = Source(ctx);
        var depth = Tools.Int(args, "tree_depth", DefaultDepth);
        var nodes = Tools.Int(args, "max_nodes", DefaultNodes);
        DissectedFrame result;
        JsonObject head = [];
        if (args["seq"] is { } seqNode)
        {
            var seq = Json.AsLong(seqNode);
            var frame = source.GetFrame(seq) ?? throw new ToolException($"frame {seq} is no longer in the buffer (or not yet captured)",
                "check status.buffer.oldest_seq and last_seq");
            result = source.Dissect(frame);
            head["t"] = frame.TMs;
            head["k"] = frame.Kind;
        }
        else if (args["hex"] is { } hexNode)
        {
            result = source.DissectBytes(ParseHex(hexNode.GetValue<string>()), Tools.Str(args, "dir", ""));
        }
        else
        {
            throw new ToolException("give `seq` or `hex`");
        }

        var answer = Fit(ctx, result, depth, nodes);
        foreach (var (key, value) in head)
        {
            answer[key] = value?.DeepClone();
        }

        return Task.FromResult<JsonNode>(answer);
    }

    // Renders the tree and halves the node budget until the answer fits the size cap.
    private static JsonObject Fit(ToolContext ctx, DissectedFrame result, int depth, int nodes)
    {
        while (true)
        {
            var json = DissectionJson.ToJson(result, depth, nodes);
            if (Json.Dumps(json).Length <= ctx.Limits.MaxResponseChars - 200 || nodes <= 5)
            {
                return json;
            }

            nodes /= 2;
        }
    }

    private static byte[] ParseHex(string text)
    {
        var hex = text.Replace(" ", "").Replace(":", "");
        if (hex.Length is 0 or > MaxHexChars || hex.Length % 2 != 0 || !hex.All(Uri.IsHexDigit))
        {
            throw new ToolException("hex must be an even number of hex digits (access address, header, payload, CRC)");
        }

        return Convert.FromHexString(hex);
    }

    // ------------------------------------------------------------------ get_connections

    private static Task<JsonNode> GetConnections(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var connections = Source(ctx).Connections();
        var list = new JsonArray();
        foreach (var c in connections)
        {
            list.Add(ConnectionJson(c));
        }

        return Task.FromResult<JsonNode>(new JsonObject { ["connections"] = list, ["count"] = connections.Count });
    }

    private static JsonObject ConnectionJson(ConnectionInfo c)
    {
        var json = ConnectionFields(c);
        if (c.Dongle is not null)
        {
            json["dongle"] = c.Dongle; // several dongles: the dongle that follows the connection
        }

        return json;
    }

    private static JsonObject ConnectionFields(ConnectionInfo c) => new()
    {
        ["id"] = c.Id, ["aa"] = c.AccessAddress, ["initiator"] = c.Initiator, ["advertiser"] = c.Advertiser, ["state"] = c.State,
        ["reason"] = c.Reason, ["interval_ms"] = c.IntervalMs, ["latency"] = c.Latency, ["timeout_ms"] = c.TimeoutMs, ["hop"] = c.Hop,
        ["chsel"] = c.ChSel, ["map"] = c.ChannelMap, ["encryption"] = c.Encryption, ["pairing_seen"] = c.PairingSeen, ["frames"] = c.Frames,
        ["missed_events"] = c.MissedEvents, ["retransmissions"] = c.Retransmissions, ["gatt_entries"] = c.GattEntries, ["peer"] = c.Peer,
        ["first_seq"] = c.FirstSeq, ["last_seq"] = c.LastSeq,
    };

    // ------------------------------------------------------------------ get_gatt_map

    private static Task<JsonNode> GetGattMap(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var source = Source(ctx);
        var key = args["address"]!.GetValue<string>();
        var map = source.GattMap(key, Tools.Int(args, "limit", MaxMapEntries))
            ?? throw new ToolException($"no GATT information for '{key}'", "call get_connections and use its `peer` or `aa` value");
        var entries = new JsonArray();
        foreach (var e in map.Entries)
        {
            entries.Add(new JsonObject
            {
                ["handle"] = e.Handle, ["end"] = e.Handle == e.EndHandle ? null : e.EndHandle, ["kind"] = e.Kind, ["uuid"] = e.Uuid, ["name"] = e.Name,
                ["props"] = e.Properties, ["service"] = e.Service, ["quality"] = e.Quality,
            });
        }

        var answer = new JsonObject { ["peer"] = map.Peer, ["device_name"] = map.DeviceName, ["count"] = entries.Count, ["truncated"] = map.Truncated, ["entries"] = entries };
        while (entries.Count > 1 && Json.Dumps(answer).Length > ctx.Limits.MaxResponseChars)
        {
            entries.RemoveAt(entries.Count - 1); // keep the head: handles are ordered
            answer["count"] = entries.Count;
            answer["truncated"] = true;
        }

        return Task.FromResult<JsonNode>(answer);
    }
}
