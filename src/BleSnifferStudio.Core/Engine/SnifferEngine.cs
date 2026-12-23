// Engine: the hub of the application (port of engine.py). Owns the ring buffer, device registry, recorder, subscribers and
// the dongle units (one per dongle, see DongleUnit).
//
// Data flow (threads)
//   serial reader thread of a unit --decode--> unit --Ingest--> [gate] buffer + devices + counters + notify [unlock] --> subscribers
//   MCP / UI callers  --> configure / start / stop / follow / mark / wait_for / get_frames / ...
//   link supervisor of a unit --OnConnect--> re-apply the desired configuration of that unit
//
// Two kinds of lock keep it deadlock free: _gate guards the data the readers write and the callers read (held only for
// short, non-blocking sections); every unit has its own _ctl that serialises its control operations (anything that talks to
// the dongle and may block up to the command timeout). The reader threads never take a _ctl.

using System.Diagnostics;
using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Link;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;
using BleSnifferStudio.Recording;
using BleSnifferStudio.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BleSnifferStudio.Engine;

/// <summary>
/// Capture engine; see the file header.
/// </summary>
public sealed class SnifferEngine : ISnifferEngine, IUnitHost, IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly FrameBuffer _buffer;
    private readonly DeviceRegistry _devices = new();
    private readonly Recorder _recorder;
    private readonly DissectionService? _dissection;
    private readonly string _application;
    private readonly long _startedUs;
    private readonly List<DongleUnit> _units = [];
    private IFrameSubscriber[] _subscribers = [];
    private readonly HashSet<IFrameSubscriber> _failedSubscribers = []; // reader threads only (under the failure lock)
    private TaskCompletionSource _newFrames = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _waiters;

    /// <summary>
    /// Creates the classic single-dongle engine (unit <c>d1</c>); not connected yet, call <see cref="Open"/>.
    /// </summary>
    public SnifferEngine(ISerialOpener opener, Func<string> portSelector, EngineOptions? options = null, IClock? clock = null,
        ILogger? log = null)
        : this([new DongleSpec(DefaultDongleId, "", opener, portSelector)], options, clock, log)
    {
    }

    /// <summary>
    /// Creates the engine for the given dongles (not connected yet; call <see cref="Open"/>).
    /// </summary>
    public SnifferEngine(IReadOnlyList<DongleSpec> dongles, EngineOptions? options = null, IClock? clock = null, ILogger? log = null)
    {
        if (dongles.Count == 0)
        {
            throw new ArgumentException("at least one dongle is required", nameof(dongles));
        }

        options ??= new EngineOptions();
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogger.Instance;
        _application = options.Application;
        _buffer = new FrameBuffer(options.BufferFrames);
        _recorder = new Recorder(options.RecordDir, _clock, options.Application);
        _startedUs = _clock.NowUs();
        _dissection = options.Dissect ? new DissectionService(GetBufferedFrame, _clock, _log, options.DissectorModules) : null;
        foreach (var spec in dongles.Where(d => d.Enabled))
        {
            _units.Add(new DongleUnit(spec, this, options, _clock, _log, _dissection?.CreateAnalyzer(), new Decoder()));
        }

        Dongles = dongles;
    }

    /// <summary>
    /// Id of the dongle of the classic single-dongle setup.
    /// </summary>
    public const string DefaultDongleId = "d1";

    /// <summary>
    /// All configured dongles, enabled or not, in configuration order.
    /// </summary>
    public IReadOnlyList<DongleSpec> Dongles { get; }

    /// <summary>
    /// The units of the enabled dongles, in configuration order.
    /// </summary>
    public IReadOnlyList<DongleUnit> Units => _units;

    /// <summary>
    /// The first unit: the dongle the classic single-dongle surface describes.
    /// </summary>
    public DongleUnit Primary => _units[0];

    /// <summary>
    /// The recorder (tests replace its writer factory).
    /// </summary>
    internal Recorder Recorder => _recorder;

    /// <inheritdoc />
    public IDissectionSource? Dissection => _dissection;

    // The buffered frame with a sequence number (null when it was overwritten or cleared).
    private Frame? GetBufferedFrame(long seq)
    {
        lock (_gate)
        {
            return _buffer.Get(seq);
        }
    }

    /// <summary>
    /// The link of the primary dongle (for status details and tests).
    /// </summary>
    public DongleLink Link => Primary.Link;

    /// <summary>
    /// True while the (primary) dongle is capturing.
    /// </summary>
    public bool Running => Primary.Running;

    /// <summary>
    /// True once the (primary) dongle is connected and the on-connect apply has finished (successfully or not).
    /// </summary>
    public bool Settled => Primary.Settled;

    /// <inheritdoc />
    public string LinkState => Link.State;

    /// <inheritdoc />
    public string RecordDir => _recorder.Directory;

    /// <inheritdoc />
    public long LastSeq
    {
        get
        {
            lock (_gate)
            {
                return _buffer.LastSeq;
            }
        }
    }

    /// <summary>
    /// Current configuration of the (primary) dongle (immutable snapshot).
    /// </summary>
    public SnifferConfig Config => Primary.Config;

    // ------------------------------------------------------------ IUnitHost

    object IUnitHost.Gate => _gate;

    bool IUnitHost.Multi => false;

    void IUnitHost.Ingest(DongleUnit unit, Frame frame, long rxUs) => Ingest(unit, frame);

    void IUnitHost.StateChanged(DongleUnit unit, string state)
    {
        lock (_gate)
        {
            WakeWaiters();
        }
    }

    JsonObject? IUnitHost.ModeChanging(DongleUnit unit) => _recorder.IsActive ? _recorder.Stop() : null; // a file holds one link type only

    // ------------------------------------------------------------ lifecycle

    /// <summary>
    /// Starts the link supervisors (the dongles may be absent).
    /// </summary>
    public void Open()
    {
        foreach (var unit in _units)
        {
            unit.Open();
        }
    }

    /// <summary>
    /// Finishes a running recording, stops the dongles and releases the ports. A recording that cannot be closed
    /// (disk full) is logged and never keeps a dongle capturing or a port open.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_recorder.IsActive)
            {
                _recorder.Stop();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogError(ex, "closing the recording failed during shutdown");
        }

        await Task.WhenAll(_units.Select(u => u.CloseAsync()));
    }

    /// <inheritdoc />
    public void Subscribe(IFrameSubscriber subscriber)
    {
        lock (_gate)
        {
            _subscribers = [.. _subscribers, subscriber];
        }
    }

    /// <inheritdoc />
    public void Unsubscribe(IFrameSubscriber subscriber)
    {
        lock (_gate)
        {
            _subscribers = [.. _subscribers.Where(s => s != subscriber)];
        }
    }

    // ------------------------------------------------------- reader threads

    // Stores a frame, updates statistics, wakes waiters and feeds the subscribers.
    private void Ingest(DongleUnit? unit, Frame frame)
    {
        IFrameSubscriber[] subscribers;
        lock (_gate)
        {
            _buffer.Append(frame);
            _devices.Update(frame);
            unit?.Count(frame);
            WriteRecording(frame);
            SignalNewFrames();
            subscribers = _subscribers;
        }

        foreach (var subscriber in subscribers)
        {
            Offer(subscriber, frame);
        }
    }

    // A failing recording (disk full, file removed) ends the recording and is reported in the status; capture goes on.
    private void WriteRecording(Frame frame)
    {
        try
        {
            _recorder.Write(frame);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogError(ex, "recording failed, recording stopped");
            _recorder.Abort(ex.Message);
        }
    }

    // A failing subscriber must not tear down the serial link; it is logged once per subscriber.
    private void Offer(IFrameSubscriber subscriber, Frame frame)
    {
        try
        {
            subscriber.Offer(frame);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            bool first;
            lock (_failedSubscribers)
            {
                first = _failedSubscribers.Add(subscriber);
            }

            if (first)
            {
                _log.LogError(ex, "a frame subscriber failed; further failures of it are not logged");
            }
        }
    }

    // Wakes wait_for callers; a new completion source is only allocated when somebody is waiting (gate held).
    private void SignalNewFrames()
    {
        if (Volatile.Read(ref _waiters) > 0)
        {
            WakeWaiters();
        }
    }

    // Completes the current signal and installs a fresh one (gate held).
    private void WakeWaiters()
    {
        var old = _newFrames;
        _newFrames = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        old.TrySetResult();
    }

    // ------------------------------------------------------------ control

    /// <inheritdoc />
    public Task<JsonObject> ConfigureAsync(JsonObject updates, bool? start, CancellationToken ct = default) =>
        Primary.ConfigureAsync(updates, start, ct);

    /// <inheritdoc />
    public Task<JsonObject> StartAsync(CancellationToken ct = default) => Primary.StartAsync(ct);

    /// <inheritdoc />
    public Task<JsonObject> StopAsync(CancellationToken ct = default) => Primary.StopAsync(ct);

    /// <inheritdoc />
    public Task<JsonObject> FollowDeviceAsync(string address, int? addrType, CancellationToken ct = default) =>
        Primary.FollowDeviceAsync(address, addrType, ct);

    /// <inheritdoc />
    public Task DisconnectAsync() => Primary.DisconnectAsync();

    /// <inheritdoc />
    public void Connect() => Primary.Connect();

    // --------------------------------------------------------------- data

    /// <inheritdoc />
    public Frame Mark(string label)
    {
        var frame = Primary.HostFrame(FrameKinds.Mark, _clock.NowUs());
        frame.Label = label;
        Ingest(null, frame);
        return frame;
    }

    /// <inheritdoc />
    public FramesResult GetFrames(long since, int limit, JsonNode? filter, string order)
    {
        var flt = FrameFilter.Compile(filter);
        List<Frame> frames;
        long lastSeq, oldestSeq;
        bool gap;
        lock (_gate)
        {
            frames = _buffer.Since(since);
            lastSeq = _buffer.LastSeq;
            oldestSeq = _buffer.OldestSeq;
            gap = _buffer.HasGap(since);
        }

        var matches = frames.Where(flt.Match).ToList(); // filtered outside the lock: the reader is never held up
        if (order == "desc")
        {
            var newest = matches.Skip(Math.Max(0, matches.Count - limit)).Reverse().ToList();
            return new FramesResult(newest, lastSeq, lastSeq, oldestSeq, gap, matches.Count);
        }

        var chosen = matches.Take(limit).ToList();
        var next = matches.Count > limit ? chosen[^1].Seq : lastSeq;
        return new FramesResult(chosen, next, lastSeq, oldestSeq, gap, matches.Count);
    }

    /// <inheritdoc />
    public IReadOnlyList<Frame> GetFrameWindow(long since, int max, out long lastSeq)
    {
        lock (_gate)
        {
            lastSeq = _buffer.LastSeq;
            return _buffer.Since(since, max);
        }
    }

    /// <summary>
    /// Number of newest buffer frames <see cref="GetNewestFrames"/> examines at most.
    /// </summary>
    public const int NewestScanWindow = 20_000;

    /// <inheritdoc />
    public NewestFrames GetNewestFrames(int limit, JsonNode? filter)
    {
        var flt = FrameFilter.Compile(filter);
        List<Frame> window;
        long lastSeq;
        lock (_gate)
        {
            window = _buffer.Latest(NewestScanWindow); // constant work, whatever the buffer size
            lastSeq = _buffer.LastSeq;
        }

        var newest = new List<Frame>(Math.Min(limit, window.Count));
        for (var i = window.Count - 1; i >= 0 && newest.Count < limit; i--)
        {
            if (flt.Match(window[i]))
            {
                newest.Add(window[i]);
            }
        }

        return new NewestFrames(newest, lastSeq, window.Count);
    }

    /// <inheritdoc />
    public async Task<WaitResult> WaitForAsync(JsonNode? filter, long? since, double timeoutS, int count, CancellationToken ct = default)
    {
        var flt = FrameFilter.Compile(filter);
        var watch = Stopwatch.StartNew();
        var timeout = TimeSpan.FromSeconds(timeoutS);
        var matches = new List<Frame>();
        var linkDown = false;
        long cursor;
        lock (_gate)
        {
            cursor = since ?? _buffer.LastSeq;
        }

        long lastSeq;
        while (true)
        {
            List<Frame> batch;
            Task signal;
            lock (_gate)
            {
                batch = _buffer.Since(cursor);
                lastSeq = _buffer.LastSeq;
                // captured under the same lock as the scan: no append can slip between the two
                signal = _newFrames.Task;
                Interlocked.Increment(ref _waiters);
            }

            try
            {
                foreach (var frame in batch)
                {
                    cursor = frame.Seq;
                    if (flt.Match(frame))
                    {
                        matches.Add(frame);
                    }
                }

                if (matches.Count >= count)
                {
                    break;
                }

                var remaining = timeout - watch.Elapsed;
                if (!AnyConnected)
                {
                    linkDown = true;
                    break;
                }

                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                await Task.WhenAny(signal, Task.Delay(remaining < TimeSpan.FromMilliseconds(500) ? remaining : TimeSpan.FromMilliseconds(500), ct));
                ct.ThrowIfCancellationRequested();
            }
            finally
            {
                Interlocked.Decrement(ref _waiters);
            }
        }

        lock (_gate)
        {
            lastSeq = _buffer.LastSeq;
        }

        var matched = matches.Count >= count;
        var chosen = matched ? matches.Take(count).ToList() : matches;
        return new WaitResult(matched, !matched && !linkDown, (long)watch.Elapsed.TotalMilliseconds, chosen,
            matched ? chosen[^1].Seq : lastSeq, lastSeq, linkDown && !matched ? Link.State : null);
    }

    /// <inheritdoc />
    public JsonObject RecordStart(string name, string format) =>
        _recorder.Start(name, Config.Mode == SnifferConfig.ModeBle ? FrameKinds.Ble : FrameKinds.Xn, format);

    /// <inheritdoc />
    public JsonObject RecordStop() => _recorder.Stop();

    /// <inheritdoc />
    public JsonObject SavePcap(string name, long since, long? until, JsonNode? filter, int limit, string format)
    {
        var flt = FrameFilter.Compile(filter);
        List<Frame> frames;
        lock (_gate)
        {
            frames = _buffer.Since(since);
        }

        var selected = frames.Where(f => (until is null || f.Seq <= until) && (f.Kind == FrameKinds.Mark || flt.Match(f)))
            .Take(limit).ToList();
        return FrameExport.Export(_recorder.Directory, name, selected, format, _clock, _application);
    }

    /// <inheritdoc />
    public JsonArray ListRecordings(int limit) => _recorder.List(limit);

    /// <inheritdoc />
    public JsonObject ClearBuffer(bool devices)
    {
        lock (_gate)
        {
            var cleared = _buffer.Count;
            _buffer.Clear();
            if (devices)
            {
                _devices.Clear();
            }

            return new JsonObject { ["cleared"] = cleared, ["last_seq"] = _buffer.LastSeq };
        }
    }

    /// <inheritdoc />
    public JsonObject ListDevices(string kind, int? minRssi, double? seenWithinS, string sort, int limit)
    {
        lock (_gate)
        {
            var (entries, total) = _devices.Query(kind, minRssi, seenWithinS, sort, limit, _clock.NowUs() / 1000);
            return new JsonObject
            {
                ["devices"] = new JsonArray(entries.Select(e => (JsonNode)e.ToJson()).ToArray()), ["total"] = total,
            };
        }
    }

    // True while at least one dongle is connected.
    private bool AnyConnected => _units.Any(u => u.Link.State == LinkStates.Connected);

    /// <inheritdoc />
    public JsonObject Status()
    {
        var nowUs = _clock.NowUs();
        var primary = Primary;
        var counters = primary.CountersJson();
        JsonObject buffer;
        lock (_gate)
        {
            buffer = new JsonObject
            {
                ["count"] = _buffer.Count, ["capacity"] = _buffer.Capacity, ["oldest_seq"] = _buffer.OldestSeq,
                ["last_seq"] = _buffer.LastSeq,
            };
        }

        var link = primary.Link;
        return new JsonObject
        {
            ["fw"] = link.FwVersion, ["fw_ok"] = link.FwOk, ["port"] = link.Port, ["link"] = link.State, ["mode"] = primary.Config.Mode,
            ["running"] = primary.Running, ["want_running"] = primary.WantRunning, ["config"] = primary.Config.Effective(),
            ["recording"] = _recorder.Status(), ["follow"] = primary.FollowStatus(), ["buffer"] = buffer, ["counters"] = counters,
            ["recording_error"] = _recorder.Failure, ["last_error"] = primary.LastError ?? _recorder.Failure ?? link.LastError,
            ["uptime_s"] = (nowUs - _startedUs) / 1_000_000, ["now_ms"] = nowUs / 1000, ["diag"] = primary.DiagJson(),
        };
    }
}
