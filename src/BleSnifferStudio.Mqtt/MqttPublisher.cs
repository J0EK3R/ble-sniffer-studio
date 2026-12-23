// MQTT publisher: frames per address, retained status with last will, markers and events.
//
// Threading: the engine's reader thread only calls Offer(), which writes into a bounded channel without blocking
// (overflow or a missing broker connection = counted drop). One pump task drains the channel, applies filter,
// de-duplication and the token buckets and publishes; one connection task owns connect / reconnect / status.
// A dead or stalled broker therefore never slows the capture down. Markers, events and status are never rate limited.

using System.Text.Json.Nodes;
using System.Threading.Channels;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Mqtt.HomeAssistant;
using BleSnifferStudio.Model;
using BleSnifferStudio.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BleSnifferStudio.Mqtt;

/// <summary>
/// Timings of the publisher (tests shorten them).
/// </summary>
public sealed class MqttPublisherOptions
{
    /// <summary>First reconnect delay.</summary>
    public TimeSpan ReconnectInitial { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Largest reconnect delay.</summary>
    public TimeSpan ReconnectMax { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How often the status is compared with the last published one.</summary>
    public TimeSpan StatusCheck { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A failing broker is logged at most this often.</summary>
    public TimeSpan FailLogInterval { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>A Home Assistant message that the broker does not accept in this time ends the session (it reconnects).</summary>
    public TimeSpan HaPublishTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A command from Home Assistant that takes longer is reported as timed out.</summary>
    public TimeSpan HaCommandTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Shortest time between two executed commands.</summary>
    public TimeSpan HaCommandSpacing { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Fixed part of the delay between a Home Assistant birth message and the new discovery.</summary>
    public TimeSpan HaRepublishDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Random part (0 up to this) of that delay, so a restart of Home Assistant does not make every client answer at once.</summary>
    public TimeSpan HaRepublishJitter { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>A birth message closer than this to the previous one is ignored.</summary>
    public TimeSpan HaBirthGap { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Publishes engine frames to an MQTT broker.
/// </summary>
public sealed class MqttPublisher : IFrameSubscriber, IAsyncDisposable
{
    /// <summary>Entries of the per-topic bucket table and the de-duplication table.</summary>
    public const int TableMax = 2000;

    private const int QosFrames = 0;
    private const int QosEvents = 1;

    private readonly MqttSettings _settings;
    private readonly Func<JsonObject> _statusProvider;
    private readonly IMqttConnectionFactory _factory;
    private readonly IClock _clock;
    private readonly MqttPublisherOptions _options;
    private readonly ILogger _log;
    private readonly string _base;
    private readonly Channel<Frame> _queue;
    private readonly FrameFilter _filter;
    private readonly TokenBucket _global;
    private readonly LruTable<TokenBucket> _buckets = new(TableMax);
    private readonly Dedupe _dedupe;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _statusLock = new();
    private readonly IDissectionSource? _decoded; // opt-in: dissected summaries next to the raw frames
    private readonly HaBridge _ha; // Home Assistant discovery, state and commands

    private volatile IMqttConnection? _connection; // set while connected and announced
    private volatile IMqttConnection? _session; // the established client from the start of the session (even while it is being announced) until the session disposed it
    private volatile bool _accepting; // a session is being announced or served: frames may be queued
    private volatile TaskCompletionSource? _announced; // completed when the session is announced (or over)
    private Task? _connectionTask;
    private Task? _pumpTask;
    private long _published;
    private long _suppressed;
    private long _dropped;
    private volatile int _connectFailures;
    private volatile string? _lastError;
    private string? _lastStatusKey;
    private readonly Dictionary<string, string> _dongleKeys = []; // id -> last published state (several dongles; status task only)
    private readonly HashSet<string> _announcedDongles = []; // dongles whose availability is retained on the broker
    private DateTime _lastStatusAt = DateTime.MinValue;

    /// <summary>
    /// Creates the publisher (not started).
    /// </summary>
    /// <param name="settings">The [mqtt] settings.</param>
    /// <param name="statusProvider">Returns the engine status (the status tool answer).</param>
    /// <param name="factory">Creates broker connections.</param>
    /// <param name="clock">Time source of rate limiting and de-duplication.</param>
    /// <param name="options">Timings.</param>
    /// <param name="log">Logger.</param>
    /// <param name="decoded">When set, published BLE frames also get a summary on the decoded topics (off by default).</param>
    /// <param name="haControl">What Home Assistant may operate; without it (or with <c>ha_control</c> off) no command topic is subscribed.</param>
    /// <param name="haStateDirectory">Directory of the file that remembers the published Home Assistant device; null = not remembered.</param>
    public MqttPublisher(MqttSettings settings, Func<JsonObject> statusProvider, IMqttConnectionFactory factory, IClock? clock = null,
        MqttPublisherOptions? options = null, ILogger? log = null, IDissectionSource? decoded = null, IHaControl? haControl = null,
        string? haStateDirectory = null)
    {
        _decoded = decoded;
        _settings = settings;
        _statusProvider = statusProvider;
        _factory = factory;
        _clock = clock ?? SystemClock.Instance;
        _options = options ?? new MqttPublisherOptions();
        _log = log ?? NullLogger.Instance;
        _base = $"{settings.Prefix}/{settings.Id}";
        _queue = Channel.CreateBounded<Frame>(new BoundedChannelOptions(settings.QueueSize)
        {
            SingleReader = true, FullMode = BoundedChannelFullMode.Wait,
        });
        _filter = FrameFilter.Compile(settings.Filter);
        _global = new TokenBucket(settings.MaxTotalPerS, settings.MaxTotalPerS, _clock);
        _dedupe = new Dedupe(settings.AdvDedupeMs, _clock);
        _ha = new HaBridge(settings, _base, statusProvider, haControl, _clock, _options, _log, haStateDirectory);
    }

    /// <summary>
    /// True while the broker connection is established.
    /// </summary>
    public bool Connected => _connection is not null;

    /// <summary>
    /// Starts connecting (asynchronously, with retries) and publishing.
    /// </summary>
    public void Start()
    {
        _pumpTask = Task.Run(PumpAsync);
        _connectionTask = Task.Run(ConnectionLoopAsync);
    }

    /// <summary>
    /// Called by the engine for every frame; never blocks.
    /// </summary>
    public void Offer(Frame frame)
    {
        // Frames are accepted as soon as the connection exists, also while "online" and the status are still being published:
        // a client that waits for the availability message may start sending at once (the pump holds them until announced).
        if (!_accepting || !_queue.Writer.TryWrite(frame))
        {
            Interlocked.Increment(ref _dropped);
        }
    }

    /// <summary>
    /// State for the status tool.
    /// </summary>
    public JsonObject Status() => new()
    {
        ["enabled"] = true, ["connected"] = Connected, ["published"] = Interlocked.Read(ref _published),
        ["suppressed"] = Interlocked.Read(ref _suppressed), ["dropped"] = Interlocked.Read(ref _dropped),
        ["connect_failures"] = _connectFailures, ["last_error"] = _lastError, ["ha"] = _ha.Counters(),
    };

    /// <summary>
    /// Publishes <c>offline</c> explicitly (if connected), disconnects and stops the tasks.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        await _stop.CancelAsync();
        _queue.Writer.TryComplete();
        await Task.WhenAll(Quiet(_pumpTask), Quiet(_connectionTask)).ConfigureAwait(false);
        var connection = _session; // also a session that was cancelled while "online" was out but the status was not
        _connection = null;
        _session = null;
        if (connection is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await connection.PublishAsync($"{_base}/availability", "offline", QosEvents, true, timeout.Token);
                foreach (var id in _announcedDongles)
                {
                    await connection.PublishAsync(MqttTopics.DongleAvailabilityTopic(_base, id), "offline", QosEvents, true, timeout.Token);
                }

                await connection.DisconnectAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _log.LogDebug(ex, "MQTT shutdown publish failed"); // the broker sends the last will instead
            }

            await connection.DisposeAsync();
        }

        _stop.Dispose();
    }

    // Waits for a background task; its failure is logged but never rethrown (shutdown must go on).
    private async Task Quiet(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // normal end
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogError(ex, "an MQTT background task had failed");
        }
    }

    // ----------------------------------------------------------- connection

    // Connect, serve until the connection is lost, back off, repeat.
    private async Task ConnectionLoopAsync()
    {
        var delay = _options.ReconnectInitial;
        DateTime? lastFailLog = null;
        while (!_stop.IsCancellationRequested)
        {
            IMqttConnection? connection = null;
            var lost = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                connection = CreateConnection();
                connection.Lost += reason => lost.TrySetResult(reason);
                await connection.ConnectAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                await DisposeQuietAsync(connection);
                return;
            }
            catch (MqttConnectException ex)
            {
                await DisposeQuietAsync(connection);
                _connectFailures++;
                _lastError = ex.Message;
                if (lastFailLog is null || DateTime.UtcNow - lastFailLog >= _options.FailLogInterval)
                {
                    lastFailLog = DateTime.UtcNow;
                    _log.LogWarning("MQTT {Error}; retrying, {Count} failed attempt(s) so far", ex.Message, _connectFailures);
                }

                await DelayAsync(delay);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, _options.ReconnectMax.Ticks));
                continue;
            }

            delay = _options.ReconnectInitial;
            if (_connectFailures > 0)
            {
                _log.LogInformation("MQTT broker reachable again after {Count} failed attempt(s)", _connectFailures);
            }

            (_connectFailures, _lastError, lastFailLog) = (0, null, null);
            _log.LogInformation("MQTT connected to {Host}:{Port}", _settings.Host, _settings.Port);
            await ServeAsync(connection, lost.Task);
        }
    }

    // Builds the client; a setup error (unreadable CA file, bad TLS options) counts as a failed connect attempt.
    private IMqttConnection CreateConnection()
    {
        try
        {
            return _factory.Create($"{_base}/availability");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or MqttConnectException))
        {
            throw new MqttConnectException($"cannot set up the connection: {ex.Message}");
        }
    }

    private static async Task DisposeQuietAsync(IMqttConnection? connection)
    {
        if (connection is not null)
        {
            await connection.DisposeAsync();
        }
    }

    // One established session; frames are accepted while it lasts.
    private async Task ServeAsync(IMqttConnection connection, Task<string> lost)
    {
        var announced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _announced = announced;
        _accepting = true;
        try
        {
            await ServeSessionAsync(connection, lost, announced);
        }
        finally
        {
            _accepting = false;
            announced.TrySetResult(); // releases a pump that waits for the announcement of a session that failed
        }
    }

    // Announce, then publish the status periodically until the connection is lost.
    private async Task ServeSessionAsync(IMqttConnection connection, Task<string> lost, TaskCompletionSource announced)
    {
        await using var ha = _ha.Begin(connection, lost, _stop.Token);
        _session = connection; // from here on DisposeAsync is responsible for it (offline, disconnect, dispose) if the session is cancelled
        try
        {
            _lastStatusKey = null; // force a status publish
            _dongleKeys.Clear();
            await ha.AnnounceDiscoveryAsync(); // entities first, so they exist before they become available
            await connection.PublishAsync($"{_base}/availability", "online", QosEvents, true, _stop.Token);
            await PublishStatusAsync(connection, false);
            _connection = connection; // the pump publishes frames from now on
            announced.TrySetResult();
            await ha.StartAsync();
            while (!_stop.IsCancellationRequested && !lost.IsCompleted)
            {
                await Task.WhenAny(lost, Task.Delay(_options.StatusCheck, _stop.Token));
                if (!lost.IsCompleted)
                {
                    await PublishStatusAsync(connection, DateTime.UtcNow - _lastStatusAt < TimeSpan.FromSeconds(_settings.StatusIntervalS));
                    await ha.TickAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
            return; // shutdown: DisposeAsync publishes offline
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _lastError = $"connection lost: {ex.Message}";
        }

        if (_stop.IsCancellationRequested)
        {
            return;
        }

        if (lost.IsCompleted)
        {
            _lastError = $"connection lost: {lost.Result}";
        }

        _log.LogWarning("MQTT disconnected: {Error}", _lastError);
        _connection = null;
        _session = null; // disposed here: DisposeAsync must not use it again
        await connection.DisposeAsync();
    }

    private async Task DelayAsync(TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    // Retained status; with onlyIfChanged only when the interesting fields differ.
    private async Task PublishStatusAsync(IMqttConnection connection, bool onlyIfChanged)
    {
        var engineStatus = _statusProvider();
        var status = MqttTopics.BuildStatus(engineStatus);
        var key = StatusKey(status);
        var publish = true;
        lock (_statusLock)
        {
            if (onlyIfChanged && key == _lastStatusKey)
            {
                publish = false;
            }
            else
            {
                (_lastStatusKey, _lastStatusAt) = (key, DateTime.UtcNow);
            }
        }

        // several dongles: every dongle has its own retained state and availability
        if (engineStatus["dongles"] is JsonArray dongles)
        {
            await PublishDonglesAsync(connection, dongles, !publish);
        }

        if (publish)
        {
            status["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await connection.PublishAsync($"{_base}/status", Json.Dumps(status), QosEvents, true, _stop.Token);
        }
    }

    // The retained state and availability of every dongle; unchanged dongles are skipped when onlyIfChanged.
    private async Task PublishDonglesAsync(IMqttConnection connection, JsonArray dongles, bool onlyIfChanged)
    {
        foreach (var node in dongles.OfType<JsonObject>())
        {
            var id = node["id"]!.GetValue<string>();
            var state = MqttTopics.DongleStatus(node);
            var key = DongleKey(state);
            if (onlyIfChanged && _dongleKeys.TryGetValue(id, out var last) && last == key)
            {
                continue;
            }

            _dongleKeys[id] = key;
            _announcedDongles.Add(id);
            var online = state["link"]?.GetValue<string>() == "connected";
            await connection.PublishAsync(MqttTopics.DongleAvailabilityTopic(_base, id), online ? "online" : "offline", QosEvents, true, _stop.Token);
            state["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await connection.PublishAsync(MqttTopics.DongleStatusTopic(_base, id), Json.Dumps(state), QosEvents, true, _stop.Token);
        }
    }

    // The fields of a dongle state whose change triggers a new message (the counters change constantly).
    private static string DongleKey(JsonObject state)
    {
        var copy = (JsonObject)state.DeepClone();
        foreach (var counter in new[] { "rx_rate_per_s", "crc_bad", "duplicates", "reconnects" })
        {
            copy.Remove(counter);
        }

        return Json.Dumps(copy);
    }

    // The fields whose change triggers a new status message (counters and last_seq change constantly).
    private static string StatusKey(JsonObject status)
    {
        var copy = (JsonObject)status.DeepClone();
        copy.Remove("counters");
        copy.Remove("buffer");
        if (copy["dongles"] is JsonArray dongles)
        {
            foreach (var dongle in dongles.OfType<JsonObject>())
            {
                dongle.Remove("counters");
            }
        }

        return Json.Dumps(copy);
    }

    // ----------------------------------------------------------------- pump

    // Drains the channel: filter, limit, publish.
    private async Task PumpAsync()
    {
        try
        {
            await foreach (var frame in _queue.Reader.ReadAllAsync(_stop.Token))
            {
                var connection = _connection;
                if (connection is null && _accepting && _announced is { } announced)
                {
                    await announced.Task.WaitAsync(_stop.Token); // queued while "online" and the status were being published
                    connection = _connection;
                }

                if (connection is null)
                {
                    Interlocked.Increment(ref _dropped); // the broker went away while the frame was queued
                    continue;
                }

                try
                {
                    await HandleAsync(connection, frame);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Interlocked.Increment(ref _dropped); // publish failed: the connection loop notices the loss
                    _log.LogDebug(ex, "MQTT publish failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    // Filter, limit and publish one frame.
    private async Task HandleAsync(IMqttConnection connection, Frame frame)
    {
        var topic = MqttTopics.ForFrame(_base, frame);
        if (frame.Kind is FrameKinds.Mark or FrameKinds.Conn)
        {
            await PublishAsync(connection, topic, Json.Dumps(frame.ToJson()), QosEvents);
            return;
        }

        if (!_filter.Match(frame) || _dedupe.IsDuplicate(frame) || !Allowed(topic))
        {
            Interlocked.Increment(ref _suppressed);
            return;
        }

        await PublishAsync(connection, topic, MqttTopics.FramePayload(frame), QosFrames);
        await PublishDecodedAsync(connection, frame);
    }

    // The decoded summary of a frame whose raw form was just published (same filter, de-duplication and rate limits).
    private async Task PublishDecodedAsync(IMqttConnection connection, Frame frame)
    {
        if (_decoded is null || frame.Kind != FrameKinds.Ble)
        {
            return;
        }

        var tree = _decoded.Dissect(frame);
        if (MqttTopics.DecodedTopic(_base, frame, tree) is not { } topic || !Allowed(topic))
        {
            return;
        }

        await PublishAsync(connection, topic, MqttTopics.DecodedPayload(frame, tree), QosFrames);
    }

    // Per-topic and global rate limit.
    private bool Allowed(string topic)
    {
        if (!_buckets.TryGet(topic, out var bucket))
        {
            bucket = new TokenBucket(_settings.MaxPerTopicPerS, _settings.MaxPerTopicPerS, _clock);
            _buckets.Set(topic, bucket);
        }

        return bucket.Allow() && _global.Allow();
    }

    private async Task PublishAsync(IMqttConnection connection, string topic, string payload, int qos)
    {
        await connection.PublishAsync(topic, payload, qos, false, _stop.Token);
        Interlocked.Increment(ref _published);
    }
}
