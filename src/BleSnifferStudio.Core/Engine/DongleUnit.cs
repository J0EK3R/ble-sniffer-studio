// One dongle: its serial link, decoder, analyzer, desired configuration and the control operations on it.
//
// The engine (SnifferEngine) is the hub that owns everything shared (ring buffer, devices, recorder, subscribers); a unit
// owns what belongs to a single dongle. Data flow on the reader thread of the unit:
//   serial reader --OnLine--> decode --> analyzer --> host.Ingest(unit, frame, rxUs)
//
// Locking: control operations hold the unit's own _ctl semaphore (they talk to the dongle and may block up to the command
// timeout); the reader thread never takes it. Counters, the diagnostic queue and the follow state are guarded by the
// hub's data gate (host.Gate), which is only ever held for short, non-blocking sections.
//
// The unit remembers the desired state (configuration + running). While its dongle is absent or released the operations only
// store it ("pending") and it is applied on (re)connect - the firmware forgets everything whenever a host re-opens the port.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Firmware;
using BleSnifferStudio.Link;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Engine;

/// <summary>
/// What a unit needs from the hub that owns it.
/// </summary>
internal interface IUnitHost
{
    /// <summary>
    /// The data gate (guards the unit's counters, diagnostic lines and follow state as well).
    /// </summary>
    object Gate { get; }

    /// <summary>
    /// Publishes a decoded frame (dedupe, buffer, statistics, recording, subscribers). Called on the unit's reader thread.
    /// </summary>
    void Ingest(DongleUnit unit, Frame frame, long rxUs);

    /// <summary>
    /// The unit's link changed state: wake the <c>wait_for</c> callers.
    /// </summary>
    void StateChanged(DongleUnit unit, string state);

    /// <summary>
    /// The mode of the unit is about to change; returns what the hub stopped because of it (a recording) or null.
    /// </summary>
    JsonObject? ModeChanging(DongleUnit unit);

    /// <summary>
    /// True when two or more dongles are configured: frames then carry the id of their dongle.
    /// </summary>
    bool Multi { get; }
}

/// <summary>
/// What the unit knows about the connection its dongle follows; reset when the follow target or the mode changes.
/// </summary>
internal sealed class FollowState
{
    private JsonObject _snapshot = new() { ["connected"] = false };

    /// <summary>
    /// Forgets the connection events seen so far (they described an older target or mode).
    /// </summary>
    public void Reset() => _snapshot = new JsonObject { ["connected"] = false };

    /// <summary>
    /// Takes the newest connection event (<c>new</c>, <c>upd</c> or <c>lost</c>) into account.
    /// </summary>
    public void Note(Frame frame)
    {
        var ev = frame.Kind == FrameKinds.Conn ? frame.Info?.Str("ev") : null;
        if (ev is not ("new" or "upd" or "lost"))
        {
            return;
        }

        var snapshot = new JsonObject { ["connected"] = ev != "lost" };
        if (ev != "lost")
        {
            foreach (var key in new[] { "aa", "int_ms" })
            {
                if (frame.Info!.TryGetValue(key, out var value))
                {
                    snapshot[key] = Json.FromObject(value);
                }
            }
        }

        _snapshot = snapshot;
    }

    /// <summary>
    /// A copy of the state: <c>connected</c> plus <c>aa</c> / <c>int_ms</c> of the newest connection event.
    /// </summary>
    public JsonObject Snapshot() => (JsonObject)_snapshot.DeepClone();
}

/// <summary>
/// The per-dongle half of the engine; see the file header.
/// </summary>
public sealed class DongleUnit
{
    private const int DiagLines = 20; // unknown lines kept for status
    private const long RateWindowUs = 1_000_000;

    private readonly IUnitHost _host;
    private readonly SemaphoreSlim _ctl = new(1, 1);
    private readonly ILogger _log;
    private readonly IClock _clock;
    private readonly Decoder _decoder;
    private readonly LinkAnalyzer? _analyzer;
    private readonly Queue<string> _diag = new();
    private readonly Queue<long> _rate = new();
    private readonly FollowState _follow = new();

    // desired state
    private SnifferConfig _config = new();
    private volatile bool _wantRunning;
    private volatile bool _dirty = true; // the dongle does not hold the configuration yet
    private volatile bool _running; // the dongle is capturing
    private int _gen;
    private volatile int _connectApplies; // completed on-connect applies (readiness signal)
    private string? _lastError;

    // statistics (guarded by the host gate)
    private long _frames, _ble, _xn, _crcBad, _dongleDropped, _unknownLines, _duplicates;

    internal DongleUnit(DongleSpec spec, IUnitHost host, EngineOptions options, IClock clock, ILogger log, LinkAnalyzer? analyzer, Decoder decoder)
    {
        Spec = spec;
        _host = host;
        _clock = clock;
        _log = log;
        _analyzer = analyzer;
        _decoder = decoder;
        Link = new DongleLink(spec.Opener, spec.PortSelector, OnLine, clock,
            new DongleLinkOptions { RetryInitial = options.RetryInitial, RetryMax = options.RetryMax }, log)
        {
            OnConnect = OnConnectAsync,
        };
        Link.StateChanged += state =>
        {
            if (state != LinkStates.Connected)
            {
                _running = false;
                _dirty = true;
                options.Claims?.Release(spec.Id); // the port is free for the other dongles (a replug may hand it to one of them)
            }

            _host.StateChanged(this, state);
        };
    }

    /// <summary>
    /// The description this unit was created from.
    /// </summary>
    public DongleSpec Spec { get; }

    /// <summary>
    /// Short identifier of the dongle.
    /// </summary>
    public string Id => Spec.Id;

    /// <summary>
    /// The serial link (status details and tests).
    /// </summary>
    public DongleLink Link { get; }

    /// <summary>
    /// Current configuration (immutable snapshot).
    /// </summary>
    public SnifferConfig Config => _config;

    /// <summary>
    /// True while the dongle is capturing.
    /// </summary>
    public bool Running => _running;

    /// <summary>
    /// True when the dongle should capture as soon as it can.
    /// </summary>
    public bool WantRunning => _wantRunning;

    /// <summary>
    /// True once the dongle is connected and the on-connect apply has finished (successfully or not).
    /// </summary>
    public bool Settled => Link.State == LinkStates.Connected && _connectApplies > 0 && _ctl.CurrentCount == 1;

    /// <summary>
    /// The most recent error of applying the configuration, if any.
    /// </summary>
    public string? LastError => _lastError;

    private bool Connected => Link.State == LinkStates.Connected;

    /// <summary>
    /// Starts the link supervisor (the dongle may be absent).
    /// </summary>
    public void Open() => Link.Start();

    /// <summary>
    /// Releases the port (best effort stop first).
    /// </summary>
    public Task CloseAsync() => Link.CloseAsync();

    // ------------------------------------------------------- reader thread

    // Decodes one data line and hands its frames to the hub (reader thread, must never block).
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
            lock (_host.Gate)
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
            frame.Dongle = _host.Multi ? Id : null;
            _analyzer?.Analyze(frame); // never throws; before the frame becomes visible, outside the data lock
            _host.Ingest(this, frame, rxUs);
        }
    }

    /// <summary>
    /// Updates counters, the follow state and the receive rate window for a frame that was stored (host gate held).
    /// </summary>
    internal void Count(Frame frame)
    {
        _follow.Note(frame);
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

    /// <summary>
    /// Counts a frame that was dropped because another dongle delivered it first (host gate held).
    /// </summary>
    internal void CountDuplicate() => _duplicates++;

    /// <summary>
    /// A frame made by the host for this dongle's stream (a marker): stamped with the dongle's timebase.
    /// </summary>
    internal Frame HostFrame(string kind, long nowUs) => _decoder.HostFrame(kind, nowUs);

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

    // Common answer of the control tools.
    private JsonObject Result(bool applied) => new()
    {
        ["config"] = _config.Effective(), ["applied"] = applied, ["pending"] = !applied, ["running"] = _running,
        ["want_running"] = _wantRunning,
    };

    /// <summary>
    /// Merges <paramref name="updates"/> into the configuration and applies it (<paramref name="start"/> overrides running).
    /// </summary>
    public async Task<JsonObject> ConfigureAsync(JsonObject updates, bool? start, CancellationToken ct = default)
    {
        await _ctl.WaitAsync(ct);
        try
        {
            var newConfig = _config.Merge(updates); // throws ConfigException before anything changes
            JsonObject? stopped = null;
            if (newConfig.Mode != _config.Mode)
            {
                stopped = _host.ModeChanging(this); // a recording of the old mode ends here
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

    /// <summary>
    /// Starts capturing.
    /// </summary>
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

    /// <summary>
    /// Stops capturing (the buffer stays).
    /// </summary>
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

    /// <summary>
    /// Follows one BLE device (<paramref name="address"/> may be "off").
    /// </summary>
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
        lock (_host.Gate)
        {
            _follow.Reset();
        }
    }

    /// <summary>
    /// Releases the serial port (no automatic reconnect).
    /// </summary>
    public Task DisconnectAsync() => Link.ReleaseAsync();

    /// <summary>
    /// Takes the serial port again.
    /// </summary>
    public void Connect() => Link.Reacquire();

    /// <summary>
    /// Firmware update, command path: stops the receiver, sends <c>bootloader uf2</c> and lets go of the port, which is about to
    /// vanish. The wish to capture (<c>WantRunning</c>) and the configuration are kept, so the on-connect apply restores them
    /// after the new firmware has come back (it is not <see cref="StopAsync"/>, which would forget the wish).
    /// </summary>
    public async Task EnterBootloaderAsync(CancellationToken ct = default)
    {
        if (!Connected)
        {
            throw new FirmwareException(FirmwareError.NotReady, "The dongle is not connected.");
        }

        if (!Link.SupportsBootloaderCommand)
        {
            throw new FirmwareException(FirmwareError.CommandRejected, "This firmware has no bootloader command.");
        }

        await _ctl.WaitAsync(ct);
        try
        {
            await Link.CommandAsync("stop", ct: ct);
            _running = false;
            try
            {
                await Link.CommandAsync("bootloader uf2", ct: ct);
            }
            catch (DongleException ex) when (ex is not (LinkDownException or DongleTimeoutException))
            {
                throw new FirmwareException(FirmwareError.CommandRejected, "The dongle refused the bootloader command.", ex);
            }

            // the dongle resets about 100 ms after its OK; letting go now keeps the supervisor from reopening a vanished port
            await Link.ReleaseAsync();
        }
        catch (DongleException ex)
        {
            throw new FirmwareException(FirmwareError.NotReady, $"The dongle stopped answering: {ex.Message}", ex);
        }
        finally
        {
            _ctl.Release();
        }
    }

    /// <summary>
    /// Firmware update, guided path: stops the receiver and lets go of the port; the user presses the button next.
    /// The wish to capture is kept (see <see cref="EnterBootloaderAsync"/>).
    /// </summary>
    public async Task PrepareManualBootloaderAsync(CancellationToken ct = default)
    {
        await _ctl.WaitAsync(ct);
        try
        {
            if (Connected)
            {
                try
                {
                    await Link.CommandAsync("stop", ct: ct);
                    _running = false;
                }
                catch (DongleException ex)
                {
                    throw new FirmwareException(FirmwareError.NotReady, $"The dongle stopped answering: {ex.Message}", ex);
                }
            }

            await Link.ReleaseAsync();
        }
        finally
        {
            _ctl.Release();
        }
    }

    // --------------------------------------------------------------- status

    /// <summary>
    /// Counters of this dongle (the keys of <c>status.counters</c> of the classic single dongle).
    /// </summary>
    public JsonObject CountersJson()
    {
        var nowUs = _clock.NowUs();
        lock (_host.Gate)
        {
            while (_rate.Count > 0 && nowUs - _rate.Peek() > RateWindowUs)
            {
                _rate.Dequeue();
            }

            return new JsonObject
            {
                ["frames"] = _frames, ["ble"] = _ble, ["xn"] = _xn, ["crc_bad"] = _crcBad, ["dongle_dropped"] = _dongleDropped,
                ["unknown_lines"] = _unknownLines, ["reconnects"] = Link.Reconnects, ["rx_rate_per_s"] = _rate.Count,
            };
        }
    }

    /// <summary>
    /// Duplicates of this dongle that were dropped because another dongle delivered the frame first.
    /// </summary>
    public long Duplicates
    {
        get
        {
            lock (_host.Gate)
            {
                return _duplicates;
            }
        }
    }

    /// <summary>
    /// The unknown firmware lines kept for the status (newest last).
    /// </summary>
    public JsonArray DiagJson()
    {
        lock (_host.Gate)
        {
            return new JsonArray(_diag.Select(l => (JsonNode)JsonValue.Create(l)!).ToArray());
        }
    }

    /// <summary>
    /// Followed device and the state of its connection. Never connected while following is off or the mode is not BLE; only
    /// events newer than the last follow / mode change count.
    /// </summary>
    public JsonObject FollowStatus()
    {
        var config = _config;
        var following = config.Follow != "off" && config.Mode == SnifferConfig.ModeBle;
        var follow = new JsonObject { ["addr"] = following ? config.Follow : null, ["connected"] = false };
        if (!following)
        {
            return follow;
        }

        JsonObject snapshot;
        lock (_host.Gate)
        {
            snapshot = _follow.Snapshot();
        }

        foreach (var (key, value) in snapshot)
        {
            follow[key] = value?.DeepClone();
        }

        return follow;
    }
}
