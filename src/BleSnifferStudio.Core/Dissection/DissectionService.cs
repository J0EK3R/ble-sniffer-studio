// What the UI, the MCP tools and later MQTT use to look at dissected frames and connections.
//
// The service owns the stateful analyzer (called by the engine on the reader thread) and the stateless pipeline
// (called by readers on demand, never on the reader thread). Dissecting a frame is deterministic: the same frame
// always gives the same tree, because everything that depends on earlier frames was resolved at ingest time.

using BleSnifferStudio.Model;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Counters of the dissection layer for the status.
/// </summary>
/// <param name="Connections">Connections tracked.</param>
/// <param name="Peers">Devices with a GATT map.</param>
/// <param name="Dissectors">Registered dissectors.</param>
/// <param name="DissectorErrors">Dissector failures that were contained.</param>
/// <param name="AnalysisErrors">Frames whose ingest analysis failed.</param>
/// <param name="Disabled">Dissectors switched off after repeated failures.</param>
public sealed record DissectionStats(int Connections, int Peers, int Dissectors, long DissectorErrors, long AnalysisErrors, IReadOnlyList<string> Disabled);

/// <summary>
/// Read access to dissected frames and connections (implemented by the engine's dissection service).
/// </summary>
public interface IDissectionSource
{
    /// <summary>
    /// The buffered frame with this sequence number, or null if it is not (or no longer) in the buffer.
    /// </summary>
    Frame? GetFrame(long seq);

    /// <summary>
    /// The field tree of a frame.
    /// </summary>
    DissectedFrame Dissect(Frame frame);

    /// <summary>
    /// Dissects raw bytes (access address first, as in <c>Frame.Data</c>) without any connection knowledge.
    /// <paramref name="direction"/> is "M->S" or "S->M" for data channel packets and empty for advertising packets.
    /// </summary>
    DissectedFrame DissectBytes(byte[] data, string direction = "");

    /// <summary>
    /// One line description of a frame for the packet list (empty when there is nothing to say beyond the link layer fields).
    /// </summary>
    string Summary(Frame frame);

    /// <summary>
    /// The connections seen, newest first.
    /// </summary>
    IReadOnlyList<ConnectionInfo> Connections();

    /// <summary>
    /// The GATT map of a device (peer key, advertiser address or access address), or null if nothing is known.
    /// </summary>
    GattMapSnapshot? GattMap(string key, int limit = 300);

    /// <summary>
    /// Counters.
    /// </summary>
    DissectionStats Stats();

    /// <summary>
    /// Compiles a display filter; throws <see cref="DisplayFilterException"/> with a message that names the problem.
    /// </summary>
    DisplayFilter CompileFilter(string text);

    /// <summary>
    /// Field names a display filter may use.
    /// </summary>
    FieldCatalog Catalog { get; }
}

/// <summary>
/// Default implementation: analyzer plus pipeline.
/// </summary>
public sealed class DissectionService : IDissectionSource
{
    private readonly Func<long, Frame?> _lookup;
    private readonly LinkAnalyzer _analyzer;
    private readonly List<LinkAnalyzer> _analyzers = [];
    private readonly IReadOnlyList<IValueFramer> _framers;
    private readonly ILogger _log;
    private int _nextConnectionId;
    private bool _primaryTaken;
    private readonly DissectionPipeline _pipeline;

    /// <summary>
    /// Creates the service with the built-in BLE stack and the given extra modules.
    /// </summary>
    /// <param name="lookup">Finds a buffered frame by sequence number.</param>
    /// <param name="clock">Clock for the error windows.</param>
    /// <param name="log">Logger.</param>
    /// <param name="modules">More dissector modules.</param>
    /// <param name="strict">Strict tree builders (tests).</param>
    public DissectionService(Func<long, Frame?> lookup, IClock clock, ILogger log, IEnumerable<IDissectorModule>? modules = null, bool strict = false)
    {
        _lookup = lookup;
        _log = log;
        _analyzer = new LinkAnalyzer(log, NextConnectionId);
        _analyzers.Add(_analyzer);
        var registry = new DissectorRegistry();
        registry.Add(new BleDissectorModule());
        foreach (var module in modules ?? [])
        {
            registry.Add(module);
        }

        _framers = registry.Framers;
        _analyzer.SetFramers(_framers);
        _pipeline = new DissectionPipeline(registry, clock, log, null, strict);
        Catalog = new FieldCatalog();
        foreach (var module in modules ?? [])
        {
            Catalog.Add(module);
        }
    }

    /// <summary>
    /// Field names the display filter accepts (built-in plus module fields).
    /// </summary>
    public FieldCatalog Catalog { get; }

    /// <summary>
    /// Compiles a display filter against this service's field catalog; throws <see cref="DisplayFilterException"/>.
    /// </summary>
    public DisplayFilter CompileFilter(string text) => DisplayFilter.Compile(text, Catalog);

    /// <summary>
    /// The first ingest analysis (the only one with a single dongle).
    /// </summary>
    public LinkAnalyzer Analyzer => _analyzer;

    // Connection ids are unique over all analyzers (several dongles can follow connections at the same time).
    private int NextConnectionId() => Interlocked.Increment(ref _nextConnectionId);

    /// <summary>
    /// The analysis of one dongle's stream (called for every frame of that dongle, in order, on its reader thread). The first call
    /// returns the analyzer created with the service, later calls create more: the "followed connection" is a per dongle notion.
    /// </summary>
    /// <param name="dongleId">Id written into the connection list; null with a single dongle.</param>
    public LinkAnalyzer CreateAnalyzer(string? dongleId = null)
    {
        lock (_analyzers)
        {
            LinkAnalyzer analyzer;
            if (!_primaryTaken)
            {
                _primaryTaken = true;
                analyzer = _analyzer;
            }
            else
            {
                analyzer = new LinkAnalyzer(_log, NextConnectionId);
                analyzer.SetFramers(_framers);
                _analyzers.Add(analyzer);
            }

            analyzer.DongleId = dongleId;
            return analyzer;
        }
    }

    /// <summary>
    /// The dissection pipeline (selection tables, error containment).
    /// </summary>
    public DissectionPipeline Pipeline => _pipeline;

    /// <inheritdoc />
    public Frame? GetFrame(long seq) => _lookup(seq);

    /// <inheritdoc />
    public DissectedFrame Dissect(Frame frame)
    {
        var result = DissectFrame(frame);
        result.Dongle = frame.Dongle;
        return result;
    }

    private DissectedFrame DissectFrame(Frame frame)
    {
        if (frame.Kind == FrameKinds.Ble)
        {
            var data = frame.Decoded.Str("dir");
            var context = new DissectContext("ble", data ?? "", frame.Channel, frame.Rssi, frame.CrcOk == true, frame.Link, frame.Decoded.Int("evt"),
                frame.Decoded.TryGetValue("anchor", out var anchor) && anchor is true);
            var result = _pipeline.Dissect(frame.Seq, frame.Data, context, "frame", "ble");
            return frame.Link?.Fragment is { Kind: FragmentKind.Last, Sdu.IsUncertain: true } ? MarkUncertain(result) : result;
        }

        return frame.Kind == FrameKinds.Xn && XnContext(frame) is { } xn ? DissectXn(frame, xn) : Plain(frame);
    }

    // The decoded XN297L frame the decoder stored in the frame fields; null for raw captures and frames without a valid length.
    private static DissectContext? XnContext(Frame frame)
    {
        if (frame.Decoded.Str("addr") is not { } addr || frame.Decoded.Str("payload") is not { } payload)
        {
            return null;
        }

        var address = Convert.FromHexString(addr);
        var bytes = Convert.FromHexString(payload);
        // the CRC values are recomputed from the bytes: the frame only stores the verdict
        var crcCalc = Protocol.Xn297l.Crc16Genibus(OnAirBody(address, bytes));
        return new DissectContext("xn", "", frame.Channel, frame.Rssi, frame.CrcOk == true, null, null, false,
            new XnInfo(address, bytes, frame.CrcOk == true ? crcCalc : -1, crcCalc));
    }

    // Address (on air order) and payload (bit reversed) the way the CRC covers them.
    private static byte[] OnAirBody(byte[] address, byte[] payload) =>
        [.. address.Reverse(), .. payload.Select(b => Protocol.Xn297l.Rev8(b))];

    private DissectedFrame DissectXn(Frame frame, DissectContext context) =>
        _pipeline.Dissect(frame.Seq, frame.Data, context, "frame", "xn");

    // The summary (Info column, MCP) of a message reassembled from doubtful fragments says so.
    private static DissectedFrame MarkUncertain(DissectedFrame d) =>
        new(d.Seq, d.Data, d.Buffers, d.Roots, d.Summary + " (content not certain)", d.Protocol, d.Flags, d.NodeCount, d.Limited);

    /// <inheritdoc />
    public DissectedFrame DissectBytes(byte[] data, string direction = "") =>
        _pipeline.Dissect(0, data, new DissectContext("ble", direction, null, null, true, null), "frame", "ble");

    /// <inheritdoc />
    public string Summary(Frame frame) => frame.Kind switch
    {
        FrameKinds.Ble => Dissect(frame).Summary,
        FrameKinds.Xn => XnSummary(Dissect(frame)),
        _ => "",
    };

    // The plain frame layer has no summary of its own: the list keeps its legacy text unless a device protocol was recognised.
    private static string XnSummary(DissectedFrame d) => d.Protocol == XnFrameDissector.Protocol ? "" : d.Summary;

    /// <inheritdoc />
    public IReadOnlyList<ConnectionInfo> Connections()
    {
        lock (_analyzers)
        {
            return _analyzers.Count == 1 ? _analyzer.Connections() : [.. _analyzers.SelectMany(a => a.Connections()).OrderByDescending(c => c.Id)];
        }
    }

    /// <inheritdoc />
    public GattMapSnapshot? GattMap(string key, int limit = 300)
    {
        lock (_analyzers)
        {
            return _analyzers.Select(a => a.GattMap(key, limit)).FirstOrDefault(m => m is not null);
        }
    }

    /// <inheritdoc />
    public DissectionStats Stats()
    {
        AnalyzerStats[] all;
        lock (_analyzers)
        {
            all = [.. _analyzers.Select(a => a.Stats())];
        }

        var p = _pipeline.Stats();
        return new DissectionStats(all.Sum(a => a.Connections), all.Sum(a => a.Peers), p.Dissectors, p.Errors, all.Sum(a => a.Errors), p.Disabled);
    }

    // Frames without a link layer packet (events, markers, XN297L): their fields as a flat tree.
    private static DissectedFrame Plain(Frame frame)
    {
        var tree = new FieldTreeBuilder(frame.Data.Length);
        var title = frame.Kind switch
        {
            FrameKinds.Conn => "Connection event",
            FrameKinds.Mark => "Marker",
            _ => "XN297L packet",
        };
        tree.Begin(title, frame.Kind, default, null, frame.Data.Length > 0 ? new ByteRange(0, 0, frame.Data.Length) : null);
        if (frame.Kind == FrameKinds.Mark)
        {
            tree.Add("Label", "mark.label", FieldValue.OfText(frame.Label ?? ""), $"\"{frame.Label}\"");
        }

        foreach (var (key, value) in frame.MatchFields)
        {
            tree.Add(key, frame.Kind + "." + key, FieldValue.OfText(value.ToString() ?? ""), null);
        }

        tree.End();
        return tree.Build(frame.Data, frame.Seq);
    }
}
