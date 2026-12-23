// The 16 MCP tools: schemas, descriptions and handlers (port of tools.py).
//
// Answers are compact JSON and never exceed Limits.MaxResponseChars: frame lists are shortened from the end and
// flagged with truncated / next_seq. Domain failures become ToolException, which the dispatcher turns into an
// isError result so the model can read and correct them.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.Model;
using BleSnifferStudio.Recording;
using BleSnifferStudio.Storage;

namespace BleSnifferStudio.Mcp;

/// <summary>
/// Builds the tool list.
/// </summary>
public static class Tools
{
    private const int LimitGetFrames = 500;
    private const int LimitWaitCount = 20;
    private const int LimitDevices = 200;
    private const int LabelMax = 120;
    private const string DongleHint = "check status.link; the dongle may be unplugged or released";

    // ----------------------------------------------------------- schema helpers

    // Property schema: type, description, then extra keywords in the given order.
    internal static JsonObject P(string type, string description, params (string Key, JsonNode Value)[] extra)
    {
        var obj = new JsonObject { ["type"] = type, ["description"] = description };
        foreach (var (key, value) in extra)
        {
            obj[key] = value;
        }

        return obj;
    }

    internal static (string, JsonNode) Enum(params string[] values) => ("enum", new JsonArray(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()));

    internal static (string, JsonNode) Min(long v) => ("minimum", v);

    internal static (string, JsonNode) Max(long v) => ("maximum", v);

    // Object schema with additionalProperties: false.
    internal static JsonObject Schema(JsonObject properties, params string[] required) => new()
    {
        ["type"] = "object", ["properties"] = properties,
        ["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()),
        ["additionalProperties"] = false,
    };

    internal static JsonObject Props(params (string Name, JsonObject Schema)[] items)
    {
        var obj = new JsonObject();
        foreach (var (name, schema) in items)
        {
            obj[name] = schema;
        }

        return obj;
    }

    internal static JsonObject FilterSchema() => P("object", "Frame filter, all keys ANDed (lists = OR): kind, mac, aa, address, name, channel, " +
        "rssi_min, rssi_max, crc_ok, pdu, dir, hex (bytes with ?? wildcards), offset, where {decoded field: value}, label");

    private static JsonObject DetailSchema() => P("string", "compact (default), full or hex (only seq,t,d,hex)", Enum(Frame.Details));

    private static JsonObject HexBytesSchema() => P("integer", "Bytes of hex per frame (default 48)", Min(0), Max(Frame.HexBytesMax));

    // ------------------------------------------------------------------ helpers

    // Runs an engine call and translates domain exceptions into ToolException.
    internal static async Task<JsonNode> Guard(Func<Task<JsonNode>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is ConfigException or FilterException or RecordingException)
        {
            throw new ToolException(ex.Message);
        }
        catch (DongleException ex)
        {
            throw new ToolException(ex.Message, DongleHint);
        }
    }

    private static Task<JsonNode> Guard(Func<JsonNode> call) => Guard(() => Task.FromResult(call()));

    internal static string Str(JsonObject args, string key, string fallback) => args[key]?.GetValue<string>() ?? fallback;

    internal static long Long(JsonObject args, string key, long fallback) => args[key] is { } n ? Json.AsLong(n) : fallback;

    internal static int Int(JsonObject args, string key, int fallback) => (int)Long(args, key, fallback);

    internal static JsonNode? Take(JsonObject args, string key) => args[key]?.DeepClone();

    // Renders frames and drops trailing ones until the whole answer fits the size cap.
    private static (JsonArray Frames, bool Truncated) FitFrames(ToolContext ctx, IReadOnlyList<Frame> frames, string detail, int hexBytes, JsonObject baseAnswer)
    {
        var rendered = frames.Select(f => f.ToJson(detail, hexBytes)).ToList();
        var budget = ctx.Limits.MaxResponseChars - Json.Dumps(baseAnswer).Length - 64;
        long used = 0;
        var keep = 0;
        foreach (var item in rendered)
        {
            used += Json.Dumps(item).Length + 1;
            if (used > budget)
            {
                break;
            }

            keep++;
        }

        return (new JsonArray(rendered.Take(keep).Select(r => (JsonNode)r).ToArray()), keep < rendered.Count);
    }

    // Common tail of get_frames and wait_for: render the frames with the size cap.
    private static JsonObject FramesAnswer(ToolContext ctx, IReadOnlyList<Frame> frames, JsonObject args, JsonObject baseAnswer)
    {
        var detail = Str(args, "detail", Frame.DetailCompact);
        var hexBytes = Int(args, "hex_bytes", Frame.HexBytesDefault);
        var (rendered, truncated) = FitFrames(ctx, frames, detail, hexBytes, baseAnswer);
        var answer = (JsonObject)baseAnswer.DeepClone();
        answer["frames"] = rendered;
        answer["count"] = rendered.Count;
        answer["truncated"] = truncated;
        if (truncated && Str(args, "order", "asc") == "asc" && rendered.Count > 0)
        {
            answer["next_seq"] = rendered[^1]!["seq"]!.DeepClone(); // continue after the last frame that was delivered
        }

        return answer;
    }

    // ----------------------------------------------------------------- handlers

    // The optional 'dongle' argument (present in the schema only when several dongles are configured).
    private static string? DongleArg(JsonObject args) => args["dongle"]?.GetValue<string>();

    private static Task<JsonNode> Status(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var status = Guard(() => ctx.Engine.Status(DongleArg(args)));
        return StatusAnswer(ctx, status);
    }

    private static async Task<JsonNode> StatusAnswer(ToolContext ctx, Task<JsonNode> pending)
    {
        var status = (JsonObject)await pending;
        status["version"] = StudioInfo.Version;
        status["impl"] = StudioInfo.Name; // additive deviation D3: tells clients which implementation answers
        status["mqtt"] = ctx.MqttStatus?.Invoke() ?? new JsonObject { ["enabled"] = false };
        if (ctx.Engine.Dissection is { } dissection)
        {
            var stats = dissection.Stats(); // additive deviation D19
            status["dissect"] = new JsonObject
            {
                ["enabled"] = true, ["connections"] = stats.Connections, ["peers"] = stats.Peers, ["dissectors"] = stats.Dissectors,
                ["errors"] = stats.DissectorErrors, ["analysis_errors"] = stats.AnalysisErrors,
                ["disabled"] = new JsonArray(stats.Disabled.Select(d => (JsonNode)JsonValue.Create(d)!).ToArray()),
            };
        }
        return status;
    }

    private static Task<JsonNode> ListDongles(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Task.FromResult<JsonNode>(ctx.Engine.ListDongles());

    private static Task<JsonNode> Configure(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var updates = new JsonObject();
        foreach (var (key, value) in args.Where(p => p.Key is not ("start" or "dongle")))
        {
            updates[key] = value?.DeepClone();
        }

        bool? start = args["start"] is { } s ? s.GetValue<bool>() : null;
        return Guard(async () => await ctx.Engine.ConfigureAsync(updates, start, DongleArg(args), ct));
    }

    private static Task<JsonNode> Start(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Guard(async () => await ctx.Engine.StartAsync(DongleArg(args), ct));

    private static Task<JsonNode> Stop(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Guard(async () => await ctx.Engine.StopAsync(DongleArg(args), ct));

    private static Task<JsonNode> FollowDevice(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Guard(async () => await ctx.Engine.FollowDeviceAsync(args["address"]!.GetValue<string>(), args["type"] is { } t ? (int)Json.AsLong(t) : null, DongleArg(args), ct));

    private static Task<JsonNode> GetFrames(ToolContext ctx, JsonObject args, CancellationToken ct) => Guard(() =>
    {
        var result = ctx.Engine.GetFrames(Long(args, "since", 0), Int(args, "limit", 50), Take(args, "filter"), Str(args, "order", "asc"));
        var baseAnswer = new JsonObject
        {
            ["next_seq"] = result.NextSeq, ["last_seq"] = result.LastSeq, ["oldest_seq"] = result.OldestSeq, ["gap"] = result.Gap,
        };
        return FramesAnswer(ctx, result.Frames, args, baseAnswer);
    });

    private static Task<JsonNode> WaitFor(ToolContext ctx, JsonObject args, CancellationToken ct) => Guard(async () =>
    {
        var timeout = Math.Min(args["timeout_s"] is { } t ? Json.AsDouble(t) : 10, ctx.Limits.MaxWaitS);
        var result = await ctx.Engine.WaitForAsync(args["filter"]!.DeepClone(), args["since"] is { } s ? Json.AsLong(s) : null, timeout, Int(args, "count", 1), ct);
        var baseAnswer = new JsonObject
        {
            ["matched"] = result.Matched, ["timed_out"] = result.TimedOut, ["waited_ms"] = result.WaitedMs,
            ["next_seq"] = result.NextSeq, ["last_seq"] = result.LastSeq,
        };
        if (result.Link is not null)
        {
            baseAnswer["link"] = result.Link;
        }

        return (JsonNode)FramesAnswer(ctx, result.Frames, args, baseAnswer);
    });

    private static Task<JsonNode> Mark(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var frame = ctx.Engine.Mark(args["label"]!.GetValue<string>());
        return Task.FromResult<JsonNode>(new JsonObject { ["seq"] = frame.Seq, ["t_ms"] = frame.TMs });
    }

    private static Task<JsonNode> RecordStart(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Guard(() => ctx.Engine.RecordStart(args["name"]!.GetValue<string>(), Str(args, "format", RecordingFiles.FormatPcapng), DongleArg(args)));

    private static Task<JsonNode> RecordStop(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Guard(() => ctx.Engine.RecordStop());

    private static Task<JsonNode> SavePcap(ToolContext ctx, JsonObject args, CancellationToken ct) => Guard(() =>
        ctx.Engine.SavePcap(args["name"]!.GetValue<string>(), Long(args, "since", 0), args["until"] is { } u ? Json.AsLong(u) : null,
            WithDongle(Take(args, "filter"), DongleArg(args)), Int(args, "limit", 20000), Str(args, "format", RecordingFiles.FormatPcapng)));

    // The 'dongle' argument of save_pcap is a shortcut for the filter key of the same name.
    private static JsonNode? WithDongle(JsonNode? filter, string? dongle)
    {
        if (dongle is null)
        {
            return filter;
        }

        var merged = filter as JsonObject ?? [];
        if (merged.ContainsKey(FrameFilter.DongleKey))
        {
            throw new ToolException("name the dongle either as argument or in the filter, not both");
        }

        merged[FrameFilter.DongleKey] = dongle;
        return merged;
    }

    private static Task<JsonNode> ListRecordings(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Task.FromResult<JsonNode>(new JsonObject { ["recordings"] = ctx.Engine.ListRecordings(Int(args, "limit", 20)) });

    private static Task<JsonNode> ListDevices(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var result = ctx.Engine.ListDevices(Str(args, "kind", "all"), args["min_rssi"] is { } m ? (int)Json.AsLong(m) : null,
            args["seen_within_s"] is { } w ? Json.AsDouble(w) : null, Str(args, "sort", "last_seen"), Int(args, "limit", 30));
        var devices = result["devices"]!.AsArray();
        while (devices.Count > 0 && Json.Dumps(result).Length > ctx.Limits.MaxResponseChars)
        {
            devices.RemoveAt(devices.Count - 1); // keep the head of the sort order
            result["truncated"] = true;
        }

        return Task.FromResult<JsonNode>(result);
    }

    private static Task<JsonNode> ClearBuffer(ToolContext ctx, JsonObject args, CancellationToken ct) =>
        Task.FromResult<JsonNode>(ctx.Engine.ClearBuffer(args["devices"]?.GetValue<bool>() ?? true));

    // Link state in the answers of connect / disconnect: the named dongle's, otherwise the aggregate.
    private static string LinkOf(ToolContext ctx, string? dongle) =>
        dongle is null ? ctx.Engine.LinkState : ctx.Engine.Status(dongle)["link"]!.GetValue<string>();

    private static async Task<JsonNode> Disconnect(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var dongle = DongleArg(args);
        await Guard(async () =>
        {
            await ctx.Engine.DisconnectAsync(dongle);
            return new JsonObject();
        });
        return new JsonObject { ["link"] = LinkOf(ctx, dongle) };
    }

    private static async Task<JsonNode> Connect(ToolContext ctx, JsonObject args, CancellationToken ct)
    {
        var dongle = DongleArg(args);
        await Guard(() =>
        {
            ctx.Engine.Connect(dongle);
            return new JsonObject();
        });
        var deadline = DateTime.UtcNow.AddSeconds(3); // a short wait makes the answer meaningful
        while (LinkOf(ctx, dongle) != LinkStates.Connected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, ct);
        }

        return new JsonObject { ["link"] = LinkOf(ctx, dongle) };
    }

    // ----------------------------------------------------------------- registry

    private static JsonObject ConfigProps() => Props(
        ("mode", P("string", "ble or xn297l", Enum(SnifferConfig.ModeBle, SnifferConfig.ModeXn))),
        ("start", P("boolean", "Start (true) or stop (false) capturing after configuring; default: keep current state")),
        ("adv_channels", P("string", "BLE advertising channels in hop order, e.g. 37,38,39")),
        ("dwell_ms", P("integer", "BLE: ms per advertising channel, 0 = stay on the first", Min(0), Max(60000))),
        ("rssi_min", P("integer", "BLE: hide advertising packets weaker than this dBm (-127 = off)", Min(-127), Max(0))),
        ("only_advertising", P("boolean", "BLE: never follow connections")),
        ("follow_scan_rsp", P("boolean", "BLE: report SCAN_REQ/SCAN_RSP of the followed device")),
        ("follow", P("string", "BLE: AA:BB:CC:DD:EE:FF[,0|1] or off")),
        ("sync_mode", P("string", "XN297L: address, promiscuous or raw", Enum(SnifferConfig.SyncModes))),
        ("address", P("string", "XN297L address mode: 3-5 hex bytes in TX_ADDR order, e.g. C1C2C3C4C5")),
        ("address_length", P("integer", "XN297L promiscuous: address length", Min(3), Max(5))),
        ("payload_length", P("integer", "XN297L: payload length, 0 = find via CRC", Min(0), Max(64))),
        ("channels", P("string", "XN297L: RF channels (MHz-2400), e.g. 2,26,80 or 0-83 (max 84 entries)")),
        ("xn_dwell_ms", P("integer", "XN297L: ms per channel, 0 = stay on the first", Min(0), Max(60000))),
        ("rate", P("string", "XN297L data rate", Enum("nrf1m", "nrf2m", "ble1m"))),
        ("scrambled", P("boolean", "XN297L: scrambler on (default true)")),
        ("extra_bytes", P("integer", "XN297L: extra bytes captured after the frame", Min(0), Max(200))),
        ("sync", P("string", "XN297L raw mode: sync word, 3-5 hex bytes")),
        ("raw_length", P("integer", "XN297L raw mode: bytes captured after the sync word", Min(1), Max(250))));

    // Tools that take the optional 'dongle' argument when several dongles are configured, with what a call without it does.
    private static readonly Dictionary<string, string> DongleTools = new()
    {
        ["status"] = "Without it: the classic keys describe the first dongle, link and counters are summed, `dongles` lists all.",
        ["configure"] = "Without it: all enabled dongles are configured.",
        ["start"] = "Without it: all enabled dongles start.",
        ["stop"] = "Without it: all enabled dongles stop.",
        ["follow_device"] = "Without it: an idle BLE dongle is chosen (an error if none is idle).",
        ["record_start"] = "Without it: all dongles are recorded into one file (pcapng: one interface per dongle).",
        ["save_pcap"] = "Without it: the frames of all dongles are exported.",
        ["disconnect"] = "Without it: all dongles are released.",
        ["connect"] = "Without it: all dongles are taken again.",
    };

    /// <summary>
    /// The tool list of the multi dongle setup: the classic tools with an optional <c>dongle</c> argument where it makes sense, plus
    /// <c>list_dongles</c> (appended by <see cref="McpDispatcher"/> after the other tools).
    /// </summary>
    /// <param name="classic">The tool list of the single dongle setup.</param>
    /// <param name="dongleIds">Ids of the configured dongles (named in the description).</param>
    public static IReadOnlyList<ToolDefinition> ForSeveralDongles(IReadOnlyList<ToolDefinition> classic, IReadOnlyList<string> dongleIds) =>
    [
        .. classic.Select(tool =>
        {
            if (!DongleTools.TryGetValue(tool.Name, out var effect))
            {
                return tool.Name is "get_frames" or "wait_for" ? tool with { Description = tool.Description + " Filter key `dongle` narrows to one or several dongles." } : tool;
            }

            var schema = (JsonObject)tool.Schema.DeepClone();
            schema["properties"]!.AsObject()["dongle"] = P("string", "Dongle id (one of: " + string.Join(", ", dongleIds) + ")");
            return tool with { Schema = schema, Description = tool.Description + " Optional `dongle` selects one dongle. " + effect };
        }),
    ];

    /// <summary>
    /// The <c>list_dongles</c> tool.
    /// </summary>
    public static ToolDefinition ListDonglesTool() => new("list_dongles",
        "Several dongles: every configured dongle with id, label, port, USB serial, link, firmware, mode, running state, follow state, " +
        "counters and last error, plus `candidates`: serial ports that look like a dongle (and which dongle uses them).",
        Schema([]), ListDongles);

    /// <summary>
    /// All tools in the order they are listed.
    /// </summary>
    public static IReadOnlyList<ToolDefinition> Build()
    {
        var since = () => P("integer", "Only frames with seq greater than this", Min(0));
        var formats = () => P("string", "pcapng (default) or pcap", Enum("pcapng", "pcap"));
        return
        [
            new("status", "Dongle link, firmware, mode, running state, effective config, buffer seq range (use last_seq " +
                          "as `since`), counters, recording, MQTT state.", Schema([]), Status),
            new("configure", "Partially update the dongle configuration (BLE or XN297L keys, see properties) and apply " +
                             "it. Keys of the other mode are rejected. Applied again after every reconnect.", Schema(ConfigProps()), Configure),
            new("start", "Start capturing with the current configuration (BLE advertising scan by default).", Schema([]), Start),
            new("stop", "Stop capturing; the ring buffer keeps its frames.", Schema([]), Stop),
            new("follow_device", "BLE: follow a device's connection (catches its CONNECT_IND). address AA:BB:CC:DD:EE:FF " +
                                 "or 'off'; type 0 public / 1 random (default either).",
                Schema(Props(("address", P("string", "AA:BB:CC:DD:EE:FF or off")),
                    ("type", P("integer", "0 public, 1 random", ("enum", new JsonArray(0, 1))))), "address"), FollowDevice),
            new("get_frames", "Read frames after `since` (default 0) that match `filter`. Answer has next_seq to " +
                              "continue, gap=true if older frames were overwritten. t = UTC epoch ms, d = device " +
                              "microseconds.",
                Schema(Props(("since", since()), ("limit", P("integer", "Max frames (default 50)", Min(1), Max(LimitGetFrames))),
                    ("filter", FilterSchema()), ("detail", DetailSchema()), ("hex_bytes", HexBytesSchema()),
                    ("order", P("string", "asc (default) or desc (newest first)", Enum("asc", "desc")))), []), GetFrames),
            new("wait_for", "Block until `count` frames matching `filter` exist after `since`. Race-free recipe: take " +
                            "status.buffer.last_seq (or mark.seq) BEFORE the stimulus, pass it as `since`. A timeout " +
                            "returns matched=false, not an error.",
                Schema(Props(("filter", FilterSchema()), ("since", since()),
                    ("timeout_s", P("number", "Max wait, default 10", Min(0), Max(120))),
                    ("count", P("integer", "Matches needed, default 1", Min(1), Max(LimitWaitCount))),
                    ("detail", DetailSchema()), ("hex_bytes", HexBytesSchema())), "filter"), WaitFor),
            new("mark", "Insert a labelled marker (host clock) into the stream, recordings (pcapng comment) and MQTT. " +
                        "Returns its seq for use as `since`.",
                Schema(Props(("label", P("string", "Label", ("minLength", 1), ("maxLength", LabelMax)))), "label"), Mark),
            new("record_start", "Start recording packets of the current mode to a pcapng/pcap file in the record " +
                                "directory. One recording at a time; a mode change stops it.",
                Schema(Props(("name", P("string", "File name stem [A-Za-z0-9._-]{1,64}")), ("format", formats())), "name"), RecordStart),
            new("record_stop", "Finish the recording and return file path, frame count, size, markers.", Schema([]), RecordStop),
            new("save_pcap", "Export frames still in the ring buffer (retroactive recording) to a file. One link type " +
                             "per file: add filter kind when both BLE and XN297L frames are buffered.",
                Schema(Props(("name", P("string", "File name stem")), ("since", since()),
                    ("until", P("integer", "Only frames up to this seq", Min(0))), ("filter", FilterSchema()),
                    ("limit", P("integer", "Max frames (default 20000)", Min(1), Max(1_000_000))), ("format", formats())), "name"), SavePcap),
            new("list_recordings", "Newest capture files in the record directory.",
                Schema(Props(("limit", P("integer", "Default 20", Min(1), Max(200))))), ListRecordings),
            new("list_devices", "Devices seen on the air with counters and RSSI statistics.",
                Schema(Props(("kind", P("string", "ble, xn or all", Enum("ble", "xn", "all"))),
                    ("min_rssi", P("integer", "Best RSSI at least this dBm")),
                    ("seen_within_s", P("number", "Seen within the last N seconds", Min(0))),
                    ("sort", P("string", "last_seen (default), rssi or count", Enum("last_seen", "rssi", "count"))),
                    ("limit", P("integer", "Default 30", Min(1), Max(LimitDevices))))), ListDevices),
            new("clear_buffer", "Empty the ring buffer (sequence numbers continue) and, by default, the device table.",
                Schema(Props(("devices", P("boolean", "Also clear the device table (default true)")))), ClearBuffer),
            new("disconnect", "Release the serial port (e.g. for Wireshark live capture); no auto-reconnect.", Schema([]), Disconnect),
            new("connect", "Take the serial port again after disconnect.", Schema([]), Connect),
        ];
    }
}
