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
    private readonly FrameDeduper? _deduper;
    private readonly EngineOptions _options;
    private long _duplicates; // frames dropped because another dongle delivered them first (guarded by _gate)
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
        _options = options;
        Multi = dongles.Count >= 2;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogger.Instance;
        _application = options.Application;
        _buffer = new FrameBuffer(options.BufferFrames);
        _recorder = new Recorder(options.RecordDir, _clock, options.Application) { DongleDescriber = DescribeDongle };
        _startedUs = _clock.NowUs();
        _dissection = options.Dissect ? new DissectionService(GetBufferedFrame, _clock, _log, options.DissectorModules) : null;
        var enabled = dongles.Where(d => d.Enabled).ToList();
        foreach (var spec in enabled)
        {
            // several dongles: each one gets its own analyzer (the "followed connection" is per dongle) and a drift tracking timebase
            _units.Add(new DongleUnit(spec, this, options, _clock, _log, _dissection?.CreateAnalyzer(Multi ? spec.Id : null), new Decoder(align: enabled.Count >= 2)));
        }

        if (enabled.Count >= 2 && options.DedupeWindowMs > 0)
        {
            _deduper = new FrameDeduper(options.DedupeWindowMs);
        }

        Dongles = dongles;
    }

    /// <summary>
    /// Id of the dongle of the classic single-dongle setup.
    /// </summary>
    public const string DefaultDongleId = "d1";

    /// <summary>
    /// True when two or more dongles are configured (enabled or not): the multi dongle surface is in use.
    /// </summary>
    public bool Multi { get; }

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
    /// True while any dongle is capturing.
    /// </summary>
    public bool Running => _units.Any(u => u.Running);

    /// <summary>
    /// True once every enabled dongle is connected and its on-connect apply has finished (successfully or not).
    /// </summary>
    public bool Settled => _units.All(u => u.Settled);

    /// <summary>
    /// Link state of the application: that of the dongle with one dongle; with several <c>connected</c> (all), <c>partial</c>
    /// (some), <c>released</c> (all released) or <c>disconnected</c> (none).
    /// </summary>
    public string LinkState => AggregateState(_units.Select(u => u.Link.State).ToList());

    // The combined state of several links.
    private static string AggregateState(IReadOnlyList<string> states)
    {
        if (states.Count == 1)
        {
            return states[0];
        }

        var connected = states.Count(s => s == LinkStates.Connected);
        return connected == states.Count ? LinkStates.Connected
            : connected > 0 ? "partial"
            : states.All(s => s == LinkStates.Released) ? LinkStates.Released : LinkStates.Disconnected;
    }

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

    bool IUnitHost.Multi => Multi;

    void IUnitHost.Ingest(DongleUnit unit, Frame frame, long rxUs)
    {
        // a frame another dongle delivered a moment ago is dropped (its own analyzer has seen it already)
        if (_deduper is not null && FrameDeduper.Applies(frame) && _deduper.IsDuplicate(unit.Id, frame, rxUs))
        {
            lock (_gate)
            {
                unit.CountDuplicate();
                _duplicates++;
            }

            return;
        }

        Ingest(unit, frame);
    }

    void IUnitHost.StateChanged(DongleUnit unit, string state)
    {
        lock (_gate)
        {
            WakeWaiters();
        }
    }

    // a single dongle recording holds one link type only; with several dongles each (dongle, link type) is an interface of the file
    JsonObject? IUnitHost.ModeChanging(DongleUnit unit) => !Multi && _recorder.IsActive ? _recorder.Stop() : null;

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

        await Task.WhenAll(_units.Select(async u =>
        {
            try
            {
                await u.CloseAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _log.LogError(ex, "closing dongle '{Id}' failed during shutdown", u.Id); // the others are still closed
            }
        }));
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

    // The unit of a dongle id; a clear error names the valid ids.
    private DongleUnit UnitOf(string id)
    {
        if (_units.FirstOrDefault(u => u.Id == id) is { } unit)
        {
            return unit;
        }

        throw new ConfigException(Dongles.Any(d => d.Id == id)
            ? $"dongle '{id}' is disabled"
            : $"unknown dongle '{id}'; valid ids: {string.Join(", ", Dongles.Select(d => d.Id))}");
    }

    /// <summary>
    /// Applies the startup configuration of every enabled dongle (its <c>initial</c> keys and autostart flag), all in parallel.
    /// </summary>
    public async Task StartupAsync(CancellationToken ct = default)
    {
        if (!Multi)
        {
            await Primary.ConfigureAsync(Primary.Spec.Initial, Primary.Spec.Autostart, ct); // one dongle: its error is the error
            return;
        }

        // several dongles: a failing one (old firmware, silent) must not stop the others nor the application; the unit keeps
        // its error and applies its configuration again after the next reconnect
        var outcomes = await Task.WhenAll(_units.Select(async unit =>
        {
            try
            {
                await unit.ConfigureAsync(unit.Spec.Initial, unit.Spec.Autostart, ct);
                return (Exception?)null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                _log.LogWarning("dongle '{Id}': startup configuration failed: {Message}", unit.Id, ex.Message);
                return ex;
            }
        }));
        if (outcomes.All(e => e is not null))
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(outcomes[0]!).Throw(); // every dongle failed
        }
    }

    // Runs a control operation on every enabled dongle in parallel and combines the answers: one failing dongle is reported
    // under its id and does not fail the others; the call fails only when every dongle failed.
    private async Task<JsonObject> OnAllAsync(Func<DongleUnit, Task<JsonObject>> operation)
    {
        var outcomes = await Task.WhenAll(_units.Select(async unit =>
        {
            try
            {
                return (unit.Id, Result: await operation(unit), Error: (Exception?)null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                return (unit.Id, Result: (JsonObject?)null, Error: ex);
            }
        }));
        if (outcomes.All(o => o.Error is not null))
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(outcomes[0].Error!).Throw();
        }

        var dongles = new JsonObject();
        foreach (var (id, result, error) in outcomes)
        {
            dongles[id] = result ?? new JsonObject { ["error"] = error!.Message };
        }

        var done = outcomes.Where(o => o.Result is not null).Select(o => o.Result!).ToList();
        var applied = outcomes.All(o => o.Result?["applied"]?.GetValue<bool>() == true);
        var answer = new JsonObject
        {
            ["config"] = Primary.Config.Effective(), ["applied"] = applied, ["pending"] = !applied,
            ["running"] = _units.Any(u => u.Running), ["want_running"] = _units.Any(u => u.WantRunning),
        };
        if (done.Select(r => r["recording_stopped"]).FirstOrDefault(r => r is not null) is { } stopped)
        {
            answer["recording_stopped"] = stopped.DeepClone();
        }

        answer["dongles"] = dongles;
        return answer;
    }

    // Single dongle: the unit's own answer, byte for byte; a named dongle: its answer plus its id; none named: all dongles.
    private async Task<JsonObject> RouteAsync(string? dongle, Func<DongleUnit, Task<JsonObject>> operation)
    {
        if (dongle is null && !Multi)
        {
            return await operation(Primary);
        }

        if (dongle is null)
        {
            return await OnAllAsync(operation);
        }

        var unit = UnitOf(dongle);
        var result = await operation(unit);
        if (Multi)
        {
            result["dongle"] = unit.Id;
        }

        return result;
    }

    /// <inheritdoc />
    public Task<JsonObject> ConfigureAsync(JsonObject updates, bool? start, CancellationToken ct = default) =>
        ConfigureAsync(updates, start, null, ct);

    /// <inheritdoc />
    public Task<JsonObject> ConfigureAsync(JsonObject updates, bool? start, string? dongle, CancellationToken ct = default) =>
        RouteAsync(dongle, u => u.ConfigureAsync(updates, start, ct));

    /// <inheritdoc />
    public Task<JsonObject> StartAsync(CancellationToken ct = default) => StartAsync(null, ct);

    /// <inheritdoc />
    public Task<JsonObject> StartAsync(string? dongle, CancellationToken ct = default) => RouteAsync(dongle, u => u.StartAsync(ct));

    /// <inheritdoc />
    public Task<JsonObject> StopAsync(CancellationToken ct = default) => StopAsync(null, ct);

    /// <inheritdoc />
    public Task<JsonObject> StopAsync(string? dongle, CancellationToken ct = default) => RouteAsync(dongle, u => u.StopAsync(ct));

    /// <inheritdoc />
    public Task<JsonObject> FollowDeviceAsync(string address, int? addrType, CancellationToken ct = default) =>
        FollowDeviceAsync(address, addrType, null, ct);

    /// <inheritdoc />
    public async Task<JsonObject> FollowDeviceAsync(string address, int? addrType, string? dongle, CancellationToken ct = default)
    {
        if (dongle is not null || !Multi)
        {
            return await RouteAsync(dongle, u => u.FollowDeviceAsync(address, addrType, ct));
        }

        var off = address.ToLowerInvariant() is "off" or "" or "all";
        var ble = _units.Where(u => u.Config.Mode == SnifferConfig.ModeBle).ToList();
        if (ble.Count == 0)
        {
            throw new ConfigException("'follow_device' is only valid in mode ble: no dongle is in mode ble");
        }

        if (off)
        {
            var following = ble.Where(u => u.Config.Follow != "off").ToList();
            var stopped = new JsonObject();
            foreach (var unit in following)
            {
                try
                {
                    stopped[unit.Id] = await unit.FollowDeviceAsync("off", null, ct);
                }
                catch (Exception ex) when (ex is ConfigException or DongleException)
                {
                    stopped[unit.Id] = new JsonObject { ["error"] = ex.Message }; // reported per dongle, the others still stop
                }
            }

            return new JsonObject { ["follow"] = "off", ["applied"] = true, ["pending"] = false, ["dongles"] = stopped };
        }

        string wanted;
        try
        {
            wanted = Xn297l.ParseFollow(address).Split(',')[0]; // the stored form: 12 hex digits without colons
        }
        catch (ProtocolFormatException ex)
        {
            throw new ConfigException(ex.Message);
        }

        var chosen = ble.FirstOrDefault(u => u.Config.Follow.Split(',')[0] == wanted) // already followed: idempotent
                     ?? (ble.Count == 1 ? ble[0] : ble.FirstOrDefault(u => u.Config.Follow == "off"))
                     ?? throw new ConfigException($"every dongle in mode ble already follows a device: name one with the 'dongle' argument (ids: {string.Join(", ", ble.Select(u => u.Id))})");
        var result = await chosen.FollowDeviceAsync(address, addrType, ct);
        result["dongle"] = chosen.Id;
        return result;
    }

    /// <inheritdoc />
    public Task DisconnectAsync() => DisconnectAsync(null);

    /// <inheritdoc />
    public Task DisconnectAsync(string? dongle) =>
        dongle is null ? DisconnectAllAsync() : UnitOf(dongle).DisconnectAsync();

    // Releases every port; one dongle that fails to let go is logged and does not keep the others from doing so.
    private async Task DisconnectAllAsync()
    {
        await Task.WhenAll(_units.Select(async u =>
        {
            try
            {
                await u.DisconnectAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _log.LogWarning("dongle '{Id}': releasing the port failed: {Message}", u.Id, ex.Message);
            }
        }));
    }

    /// <inheritdoc />
    public void Connect() => Connect(null);

    /// <inheritdoc />
    public void Connect(string? dongle)
    {
        foreach (var unit in dongle is null ? _units : [UnitOf(dongle)])
        {
            unit.Connect();
        }
    }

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
        var flt = CompileFilter(filter);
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
        var flt = CompileFilter(filter);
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
        var flt = CompileFilter(filter);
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
            matched ? chosen[^1].Seq : lastSeq, lastSeq, linkDown && !matched ? LinkState : null);
    }

    /// <inheritdoc />
    public JsonObject RecordStart(string name, string format) => RecordStart(name, format, null);

    /// <inheritdoc />
    public JsonObject RecordStart(string name, string format, string? dongle)
    {
        var unit = dongle is null ? null : UnitOf(dongle);
        if (!Multi)
        {
            return _recorder.Start(name, KindOf(Primary), format);
        }

        RecordingFiles.CheckFormat(format);
        if (format == RecordingFiles.FormatPcapng)
        {
            return _recorder.StartMulti(name, dongle); // one file, one interface per dongle and link type
        }

        // classic pcap holds one link type: it needs one named dongle (and records the kind it is in now)
        return unit is null
            ? throw new RecordingException(PcapOneLinkType)
            : _recorder.Start(name, KindOf(unit), format, unit.Id);
    }

    private const string PcapOneLinkType = "classic pcap holds one link type: name a dongle or use pcapng";

    // The frame kind a dongle produces in its current mode.
    private static string KindOf(DongleUnit unit) => unit.Config.Mode == SnifferConfig.ModeBle ? FrameKinds.Ble : FrameKinds.Xn;

    // "Label (port)" of a dongle for the interface list of a recording.
    private string DescribeDongle(string id)
    {
        var spec = Dongles.FirstOrDefault(d => d.Id == id);
        var port = _units.FirstOrDefault(u => u.Id == id)?.Link.Port ?? spec?.ConfiguredPort;
        return string.Join(" ", new[] { spec?.Label, port is null ? null : $"({port})" }.Where(t => !string.IsNullOrEmpty(t)));
    }

    /// <inheritdoc />
    public JsonObject RecordStop() => _recorder.Stop();

    /// <inheritdoc />
    public JsonObject SavePcap(string name, long since, long? until, JsonNode? filter, int limit, string format)
    {
        var flt = CompileFilter(filter);
        List<Frame> frames;
        lock (_gate)
        {
            frames = _buffer.Since(since);
        }

        var selected = frames.Where(f => (until is null || f.Seq <= until) && (f.Kind == FrameKinds.Mark || flt.Match(f)))
            .Take(limit).ToList();
        return FrameExport.Export(_recorder.Directory, name, selected, format, _clock, _application, Multi, DescribeDongle);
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

    // A frame filter; frames of the single dongle setup count as dongle d1 for the 'dongle' key.
    private FrameFilter CompileFilter(JsonNode? filter) => FrameFilter.Compile(filter, Multi ? null : Primary.Id);

    // True while at least one dongle is connected.
    private bool AnyConnected => _units.Any(u => u.Link.State == LinkStates.Connected);

    /// <inheritdoc />
    public JsonObject Status() => Status(null);

    /// <inheritdoc />
    public JsonObject Status(string? dongle)
    {
        var nowUs = _clock.NowUs();
        var unit = dongle is null ? Primary : UnitOf(dongle);
        var perDongle = Multi && dongle is not null;
        var counters = Multi && !perDongle ? SummedCounters() : unit.CountersJson();
        JsonObject buffer;
        lock (_gate)
        {
            buffer = new JsonObject
            {
                ["count"] = _buffer.Count, ["capacity"] = _buffer.Capacity, ["oldest_seq"] = _buffer.OldestSeq,
                ["last_seq"] = _buffer.LastSeq,
            };
            if (perDongle)
            {
                counters["duplicates"] = unit.Duplicates;
            }
        }

        var link = unit.Link;
        var status = new JsonObject
        {
            ["fw"] = link.FwVersion, ["fw_ok"] = link.FwOk, ["port"] = link.Port, ["link"] = perDongle || !Multi ? link.State : LinkState,
            ["mode"] = unit.Config.Mode, ["running"] = unit.Running, ["want_running"] = unit.WantRunning, ["config"] = unit.Config.Effective(),
            ["recording"] = _recorder.Status(), ["follow"] = unit.FollowStatus(), ["buffer"] = buffer, ["counters"] = counters,
            ["recording_error"] = _recorder.Failure, ["last_error"] = unit.LastError ?? _recorder.Failure ?? link.LastError,
            ["uptime_s"] = (nowUs - _startedUs) / 1_000_000, ["now_ms"] = nowUs / 1000, ["diag"] = Diag(unit, perDongle),
        };
        if (perDongle)
        {
            status["dongle"] = unit.Id;
        }
        else if (Multi)
        {
            status["dongles"] = DongleList();
        }

        return status;
    }

    // Counters of all dongles added up, plus the duplicates dropped between dongles.
    private JsonObject SummedCounters()
    {
        var sum = new JsonObject();
        foreach (var unit in _units)
        {
            foreach (var (key, value) in unit.CountersJson())
            {
                sum[key] = (sum[key] is { } so ? Json.AsLong(so) : 0) + Json.AsLong(value!);
            }
        }

        lock (_gate)
        {
            sum["duplicates"] = _duplicates;
        }

        return sum;
    }

    // Unknown firmware lines: the dongle's own, or (several dongles, no dongle named) all of them prefixed with the dongle id.
    private JsonArray Diag(DongleUnit unit, bool perDongle)
    {
        if (!Multi || perDongle)
        {
            return unit.DiagJson();
        }

        return new JsonArray(_units.SelectMany(u => u.DiagJson().Select(l => (JsonNode)JsonValue.Create($"{u.Id}: {l}")!)).ToArray());
    }

    /// <inheritdoc />
    public bool IsMulti => Multi;

    /// <inheritdoc />
    public IReadOnlyList<string> DongleIds => [.. Dongles.Select(d => d.Id)];

    // The state of every configured dongle (see list_dongles).
    private JsonArray DongleList() => new(Dongles.Select(spec => (JsonNode)DongleJson(spec)).ToArray());

    // One dongle of the list: configured but disabled dongles only carry what the configuration says.
    private JsonObject DongleJson(DongleSpec spec)
    {
        var unit = _units.FirstOrDefault(u => u.Id == spec.Id);
        var json = new JsonObject { ["id"] = spec.Id, ["label"] = spec.Label, ["enabled"] = spec.Enabled };
        if (unit is null)
        {
            json["port"] = spec.ConfiguredPort;
            json["serial"] = spec.ConfiguredSerial;
            json["link"] = "disabled";
            return json;
        }

        var link = unit.Link;
        var counters = unit.CountersJson();
        counters["duplicates"] = unit.Duplicates;
        json["port"] = link.Port ?? spec.ConfiguredPort;
        json["serial"] = spec.SerialProvider?.Invoke() ?? spec.ConfiguredSerial;
        json["link"] = link.State;
        json["fw"] = link.FwVersion;
        json["fw_ok"] = link.FwOk;
        json["mode"] = unit.Config.Mode;
        json["running"] = unit.Running;
        json["want_running"] = unit.WantRunning;
        json["follow"] = unit.FollowStatus();
        json["config"] = unit.Config.Effective();
        json["counters"] = counters;
        json["last_error"] = unit.LastError ?? link.LastError;
        return json;
    }

    /// <inheritdoc />
    public JsonObject ListDongles() => new() { ["dongles"] = DongleList(), ["candidates"] = Candidates() };

    // Serial ports that look like a dongle, with the dongle that owns or names them.
    private JsonArray Candidates()
    {
        var result = new JsonArray();
        if (_options.Ports is null)
        {
            return result;
        }

        IReadOnlyList<PortInfo> ports;
        try
        {
            ports = _options.Ports.List();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "listing the serial ports failed");
            return result;
        }

        foreach (var port in ports.Where(p => PortSelection.LooksLikeDongle(p, _options.UsbIds)))
        {
            var owner = _options.Claims?.OwnerOf(port.Device)
                        ?? Dongles.FirstOrDefault(d => string.Equals(d.ConfiguredPort, port.Device, StringComparison.OrdinalIgnoreCase)
                            || (port.Serial.Length > 0 && string.Equals(d.ConfiguredSerial, port.Serial, StringComparison.OrdinalIgnoreCase)))?.Id;
            result.Add(new JsonObject
            {
                ["port"] = port.Device, ["serial"] = port.Serial.Length > 0 ? port.Serial : null, ["usb_id"] = port.UsbId.Length > 0 ? port.UsbId : null,
                ["claimed_by"] = owner,
            });
        }

        return result;
    }
}
