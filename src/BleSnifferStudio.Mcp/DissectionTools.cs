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
    ];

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

    private static JsonObject ConnectionJson(ConnectionInfo c) => new()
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
