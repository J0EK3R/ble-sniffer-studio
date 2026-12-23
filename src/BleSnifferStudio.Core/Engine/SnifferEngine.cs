// Engine: the heart of the application (port of engine.py). Owns the dongle link, decoder, ring buffer and device
// registry.
//
// Data flow (threads)
//   serial reader thread --OnLine--> decode --> [gate] buffer + devices + counters + notify [unlock] --> subscribers
//   MCP / UI callers  --> configure / start / stop / follow / mark / wait_for / get_frames / ...
//   link supervisor   --OnConnect--> re-apply the desired configuration
//
// Two locks keep it deadlock free: _gate guards the data the reader writes and the callers read (held only for short,
// non-blocking sections); _ctl serialises control operations (anything that talks to the dongle and may block up to
// the command timeout). The reader thread never takes _ctl.
//
// The engine remembers the desired state (configuration + running). While the dongle is absent or released the
// operations only store it ("pending") and it is applied on (re)connect - the firmware forgets everything whenever a
// host re-opens the port.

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
public sealed class SnifferEngine : ISnifferEngine, IAsyncDisposable
{
    private const int DiagLines = 20; // unknown lines kept for status
    private const long RateWindowUs = 1_000_000;

    private readonly object _gate = new();
    private readonly SemaphoreSlim _ctl = new(1, 1);
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly Decoder _decoder = new();
    private readonly FrameBuffer _buffer;
    private readonly DeviceRegistry _devices = new();
    private readonly Recorder _recorder;
    private readonly DissectionService? _dissection;
    private readonly string _application;
    private readonly long _startedUs;
    private readonly Queue<string> _diag = new();
    private readonly Queue<long> _rate = new();
    private IFrameSubscriber[] _subscribers = [];
    private readonly HashSet<IFrameSubscriber> _failedSubscribers = []; // reader thread only
    private TaskCompletionSource _newFrames = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _waiters;

    // desired state
    private SnifferConfig _config = new();
    private volatile bool _wantRunning;
    private volatile bool _dirty = true; // the dongle does not hold the configuration yet
    private volatile bool _running; // the dongle is capturing
    private int _gen;
    private long _followFloor; // conn events up to this seq belong to an older follow target
    private volatile int _connectApplies; // completed on-connect applies (readiness signal)
    private string? _lastError;

    // statistics (guarded by _gate)
    private long _frames, _ble, _xn, _crcBad, _dongleDropped, _unknownLines;

    /// <summary>
    /// Creates the engine (not connected yet; call <see cref="Open"/>).
    /// </summary>
    public SnifferEngine(ISerialOpener opener, Func<string> portSelector, EngineOptions? options = null, IClock? clock = null,
        ILogger? log = null)
    {
        options ??= new EngineOptions();
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogger.Instance;
        _application = options.Application;
        _buffer = new FrameBuffer(options.BufferFrames);
        _recorder = new Recorder(options.RecordDir, _clock, options.Application);
        _startedUs = _clock.NowUs();
        _dissection = options.Dissect ? new DissectionService(GetBufferedFrame, _clock, _log, options.DissectorModules) : null;
        Link = new DongleLink(opener, portSelector, OnLine, _clock,
            new DongleLinkOptions { RetryInitial = options.RetryInitial, RetryMax = options.RetryMax }, _log)
        {
            OnConnect = OnConnectAsync,
        };
        Link.StateChanged += OnState;
    }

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
    /// The dongle link (for status details and tests).
    /// </summary>
    public DongleLink Link { get; }

    /// <summary>
    /// True while the dongle is capturing.
    /// </summary>
    public bool Running => _running;

    /// <summary>
    /// True once the dongle is connected and the on-connect apply has finished (successfully or not).
    /// </summary>
    public bool Settled => Link.State == LinkStates.Connected && _connectApplies > 0 && _ctl.CurrentCount == 1;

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
    /// Current configuration (immutable snapshot).
    /// </summary>
    public SnifferConfig Config => _config;

    // ------------------------------------------------------------ lifecycle

    /// <summary>
    /// Starts the link supervisor (the dongle may be absent).
    /// </summary>
    public void Open() => Link.Start();

    /// <summary>
    /// Finishes a running recording, stops the dongle and releases the port. A recording that cannot be closed
    /// (disk full) is logged and never keeps the dongle capturing or the port open.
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

        await Link.CloseAsync();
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

    // ------------------------------------------------------- reader thread

    // Decodes one data line and publishes its frames (reader thread, must never block).
    private void OnLine(string line, long rxUs)
    {
        IReadOnlyList<Frame>? frames = null;
        try
        {
            frames = _decoder.DecodeLine(line, rxUs);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "decoding a line failed");
        }

        if (frames is null)
        {
            lock (_gate)
            {
                _unknownLines++;
                _diag.Enqueue(line.Length > 200 ? line[..200] : line);
                while (_diag.Count > DiagLines)
                {
                    _diag.Dequeue();
                }
            }

            return;
        }

        foreach (var frame in frames)
        {
            _dissection?.Analyzer.Analyze(frame); // never throws; before the frame becomes visible, outside the data lock
            Ingest(frame);
        }
    }

    // Stores a frame, updates statistics, wakes waiters and feeds the subscribers.
    private void Ingest(Frame frame)
    {
        IFrameSubscriber[] subscribers;
        lock (_gate)
        {
            _buffer.Append(frame);
            _devices.Update(frame);
            Count(frame);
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
            if (_failedSubscribers.Add(subscriber))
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
            var old = _newFrames;
            _newFrames = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            old.TrySetResult();
        }
    }

    // Updates counters and the 1 s receive rate window (gate held).
    private void Count(Frame frame)
    {
        if (frame.Kind is FrameKinds.Ble or FrameKinds.Xn)
        {
            _frames++;
            if (frame.Kind == FrameKinds.Ble)
            {
                _ble++;
            }
            else
            {
                _xn++;
            }

            if (frame.CrcOk != true)
            {
                _crcBad++;
            }

            _rate.Enqueue(frame.TsUs);
        }
        else if (frame is { Kind: FrameKinds.Conn, Info: { } info } && info.Str("ev") == "drop")
        {
            _dongleDropped += info.Int("n") ?? 0;
        }
    }

    // Link state changed: forget the running state and wake wait_for callers so they notice.
    private void OnState(string state)
    {
        if (state != LinkStates.Connected)
        {
            _running = false;
            _dirty = true;
        }

        lock (_gate)
        {
            var old = _newFrames;
            _newFrames = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            old.TrySetResult();
        }
    }

    // ------------------------------------------------------------ control

    // The link is up (supervisor): push the desired configuration into the dongle.
    private async Task OnConnectAsync()
    {
        await _ctl.WaitAsync();
        try
        {
            _dirty = true;
            try
            {
                await ApplyAsync();
            }
            finally
            {
                _connectApplies++; // handshake attempt over, whatever its outcome
            }
        }
        finally
        {
            _ctl.Release();
        }
    }

    // Sends a command; a rejection becomes a clear firmware message when firmwareText is given.
    private async Task CommandAsync(string cmd, string? firmwareText, CancellationToken ct)
    {
        try
        {
            await Link.CommandAsync(cmd, ct: ct);
        }
        catch (DongleException ex) when (firmwareText is not null && ex is not (LinkDownException or DongleTimeoutException))
        {
            throw new ConfigException(firmwareText);
        }
    }

    // Sends the complete configuration (and start if wanted). _ctl must be held.
    private async Task ApplyAsync(CancellationToken ct = default)
    {
        var config = _config;
        _lastError = null;
        try
        {
            await Link.CommandAsync("stop", ct: ct);
            _gen++;
            // every older frame was decoded before the 'stop' answer: switch the decoder now
            _decoder.SetContext(config.ToDecodeContext(_gen));
            foreach (var cmd in config.BuildCommands())
            {
                var text = cmd == "mode ble" ? SnifferConfig.FirmwareTooOld
                    : cmd.StartsWith("bfollow", StringComparison.Ordinal) ? SnifferConfig.FirmwareNoFollow : null;
                await CommandAsync(cmd, text, ct);
            }

            _dirty = false;
            _running = false;
            if (_wantRunning)
            {
                _decoder.ResetTimebase();
                await Link.CommandAsync("start", ct: ct);
                _running = true;
            }
        }
        catch (Exception ex) when (ex is DongleException or ConfigException)
        {
            _lastError = ex.Message;
            throw;
        }
    }

    private bool Connected => Link.State == LinkStates.Connected;

    // Common answer of the control tools.
    private JsonObject Result(bool applied) => new()
    {
        ["config"] = _config.Effective(), ["applied"] = applied, ["pending"] = !applied, ["running"] = _running,
        ["want_running"] = _wantRunning,
    };

    /// <inheritdoc />
    public async Task<JsonObject> ConfigureAsync(JsonObject updates, bool? start, CancellationToken ct = default)
    {
        await _ctl.WaitAsync(ct);
        try
        {
            var newConfig = _config.Merge(updates); // throws ConfigException before anything changes
            JsonObject? stopped = null;
            if (_recorder.IsActive && newConfig.Mode != _config.Mode)
            {
                stopped = _recorder.Stop(); // a file holds one link type only
            }

            if (newConfig.Follow != _config.Follow || newConfig.Mode != _config.Mode)
            {
                ResetFollowState();
            }

            _config = newConfig;
            if (start is { } s)
            {
                _wantRunning = s;
            }

            _dirty = true;
            var result = Result(false);
            if (Connected)
            {
                await ApplyAsync(ct);
                result = Result(true);
            }

            if (stopped is not null)
            {
                result["recording_stopped"] = stopped;
            }

            return result;
        }
        finally
        {
            _ctl.Release();
        }
    }

    /// <inheritdoc />
    public async Task<JsonObject> StartAsync(CancellationToken ct = default)
    {
        await _ctl.WaitAsync(ct);
        try
        {
            _wantRunning = true;
            if (!Connected)
            {
                return Result(false);
            }

            if (_dirty)
            {
                await ApplyAsync(ct);
            }
            else
            {
                _decoder.ResetTimebase();
                await Link.CommandAsync("start", ct: ct);
                _running = true;
            }

            return Result(true);
        }
        finally
        {
            _ctl.Release();
        }
    }

    /// <inheritdoc />
    public async Task<JsonObject> StopAsync(CancellationToken ct = default)
    {
        await _ctl.WaitAsync(ct);
        try
        {
            _wantRunning = false;
            if (!Connected)
            {
                return Result(false);
            }

            await Link.CommandAsync("stop", ct: ct);
            _running = false;
            return Result(true);
        }
        finally
        {
            _ctl.Release();
        }
    }

    /// <inheritdoc />
    public async Task<JsonObject> FollowDeviceAsync(string address, int? addrType, CancellationToken ct = default)
    {
        await _ctl.WaitAsync(ct);
        try
        {
            if (_config.Mode != SnifferConfig.ModeBle)
            {
                throw new ConfigException("'follow_device' is only valid in mode ble");
            }

            var text = address.ToLowerInvariant() is "off" or "" or "all" ? "off" : address;
            if (addrType is { } type && text != "off")
            {
                text = $"{text},{type}";
            }

            _config = _config.Merge(new JsonObject { ["follow"] = text });
            ResetFollowState();
            if (!Connected)
            {
                _dirty = true;
                return new JsonObject { ["follow"] = _config.Follow, ["applied"] = false, ["pending"] = true };
            }

            if (_dirty)
            {
                await ApplyAsync(ct);
            }
            else
            {
                await CommandAsync("bfollow " + _config.Follow, SnifferConfig.FirmwareNoFollow, ct);
            }

            return new JsonObject { ["follow"] = _config.Follow, ["applied"] = true, ["pending"] = false };
        }
        finally
        {
            _ctl.Release();
        }
    }

    // Forgets connection events seen so far: they described a previous follow target or mode.
    private void ResetFollowState()
    {
        lock (_gate)
        {
            _followFloor = _buffer.LastSeq;
        }
    }

    /// <inheritdoc />
    public Task DisconnectAsync() => Link.ReleaseAsync();

    /// <inheritdoc />
    public void Connect() => Link.Reacquire();

    // --------------------------------------------------------------- data

    /// <inheritdoc />
    public Frame Mark(string label)
    {
        var frame = _decoder.HostFrame(FrameKinds.Mark, _clock.NowUs());
        frame.Label = label;
        Ingest(frame);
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
                if (!Connected)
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
        _recorder.Start(name, _config.Mode == SnifferConfig.ModeBle ? FrameKinds.Ble : FrameKinds.Xn, format);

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

    /// <inheritdoc />
    public JsonObject Status()
    {
        var nowUs = _clock.NowUs();
        JsonObject counters, buffer;
        JsonArray diag;
        lock (_gate)
        {
            while (_rate.Count > 0 && nowUs - _rate.Peek() > RateWindowUs)
            {
                _rate.Dequeue();
            }

            counters = new JsonObject
            {
                ["frames"] = _frames, ["ble"] = _ble, ["xn"] = _xn, ["crc_bad"] = _crcBad, ["dongle_dropped"] = _dongleDropped,
                ["unknown_lines"] = _unknownLines, ["reconnects"] = Link.Reconnects, ["rx_rate_per_s"] = _rate.Count,
            };
            buffer = new JsonObject
            {
                ["count"] = _buffer.Count, ["capacity"] = _buffer.Capacity, ["oldest_seq"] = _buffer.OldestSeq,
                ["last_seq"] = _buffer.LastSeq,
            };
            diag = new JsonArray(_diag.Select(l => (JsonNode)JsonValue.Create(l)!).ToArray());
        }

        return new JsonObject
        {
            ["fw"] = Link.FwVersion, ["fw_ok"] = Link.FwOk, ["port"] = Link.Port, ["link"] = Link.State, ["mode"] = _config.Mode,
            ["running"] = _running, ["want_running"] = _wantRunning, ["config"] = _config.Effective(),
            ["recording"] = _recorder.Status(), ["follow"] = FollowStatus(), ["buffer"] = buffer, ["counters"] = counters,
            ["recording_error"] = _recorder.Failure, ["last_error"] = _lastError ?? _recorder.Failure ?? Link.LastError, ["uptime_s"] = (nowUs - _startedUs) / 1_000_000,
            ["now_ms"] = nowUs / 1000, ["diag"] = diag,
        };
    }

    // Followed device and the state of its connection (from the last conn frame). Never connected while following
    // is off or the mode is not BLE; only events newer than the last follow / mode change count.
    private JsonObject FollowStatus()
    {
        var config = _config;
        var following = config.Follow != "off" && config.Mode == SnifferConfig.ModeBle;
        var follow = new JsonObject { ["addr"] = following ? config.Follow : null, ["connected"] = false };
        if (!following)
        {
            return follow;
        }

        lock (_gate)
        {
            foreach (var frame in Enumerable.Reverse(_buffer.Latest(2000)))
            {
                if (frame.Seq <= _followFloor)
                {
                    break;
                }

                if (frame.Kind == FrameKinds.Conn && frame.Info?.Str("ev") is "new" or "upd" or "lost")
                {
                    var ev = frame.Info!.Str("ev");
                    follow["connected"] = ev != "lost";
                    if (ev != "lost")
                    {
                        foreach (var key in new[] { "aa", "int_ms" })
                        {
                            if (frame.Info.TryGetValue(key, out var value))
                            {
                                follow[key] = Json.FromObject(value);
                            }
                        }
                    }

                    break;
                }
            }
        }

        return follow;
    }
}
