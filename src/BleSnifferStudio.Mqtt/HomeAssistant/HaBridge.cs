// The Home Assistant side of the MQTT publisher: discovery, state, birth handling and commands, one session at a time.
//
// The bridge outlives broker sessions (counters, the pending recording name); a HaSession exists for one broker connection
// and is driven by the publisher's session loop: announce discovery, subscribe + first state, tick every status check.
// Inbound messages only land in small bounded channels; one command task per session executes them. Nothing here is
// called from the frame path, and every publish has a timeout, so a dead broker costs at most the timeout.

using System.Text.Json.Nodes;
using System.Threading.Channels;
using BleSnifferStudio.Config;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Mqtt.HomeAssistant;

/// <summary>
/// Settings and counters of the Home Assistant integration that live as long as the publisher.
/// </summary>
internal sealed class HaBridge
{
    private const int CommandQueue = 8;
    private static readonly TimeSpan WarnInterval = TimeSpan.FromSeconds(60);

    private readonly MqttSettings _settings;
    private readonly string _base;
    private readonly Func<JsonObject> _status;
    private readonly IHaControl? _control;
    private readonly IClock _clock;
    private readonly MqttPublisherOptions _options;
    private readonly ILogger _log;
    private readonly HaStateFile _file;
    private readonly HaPendingName _pending = new();
    private long _executed;
    private long _rejected;
    private long _dropped;
    private long _lastWarnUs = long.MinValue;

    /// <summary>
    /// Creates the bridge of one publisher.
    /// </summary>
    /// <param name="settings">The <c>[mqtt]</c> settings.</param>
    /// <param name="baseTopic">Base topic.</param>
    /// <param name="status">Engine status provider.</param>
    /// <param name="control">What commands may operate; without it commands are never subscribed.</param>
    /// <param name="clock">Time source.</param>
    /// <param name="options">Timings.</param>
    /// <param name="log">Logger.</param>
    /// <param name="stateDirectory">Directory of <c>ha-discovery.json</c>, or null (nothing is remembered).</param>
    public HaBridge(MqttSettings settings, string baseTopic, Func<JsonObject> status, IHaControl? control, IClock clock,
        MqttPublisherOptions options, ILogger log, string? stateDirectory)
    {
        (_settings, _base, _status, _control, _clock, _options, _log) = (settings, baseTopic, status, control, clock, options, log);
        _file = new HaStateFile(stateDirectory, log);
    }

    /// <summary>True when discovery and state are published.</summary>
    public bool Discovery => _settings.HaDiscovery;

    /// <summary>True when the command topics are subscribed (control is on and there is something to control).</summary>
    public bool Control => _settings.HaControl && _control is not null;

    /// <summary>
    /// Counters for the status of the publisher.
    /// </summary>
    public JsonObject Counters() => new()
    {
        ["discovery"] = Discovery, ["control"] = Control, ["commands"] = Interlocked.Read(ref _executed),
        ["rejected"] = Interlocked.Read(ref _rejected), ["dropped"] = Interlocked.Read(ref _dropped),
    };

    /// <summary>
    /// Starts the work for one broker connection.
    /// </summary>
    public HaSession Begin(IMqttConnection connection, Task lost, CancellationToken stop) => new(this, connection, lost, stop);

    // Counts a rejected message and writes at most one warning per minute (never the payload).
    private void Rejected(string topic, string reason)
    {
        Interlocked.Increment(ref _rejected);
        var now = _clock.NowUs();
        var last = Interlocked.Read(ref _lastWarnUs);
        if ((last == long.MinValue || now - last >= WarnInterval.TotalMicroseconds) && Interlocked.CompareExchange(ref _lastWarnUs, now, last) == last)
        {
            _log.LogWarning("Home Assistant command rejected on {Topic}: {Reason}", topic, reason);
        }
    }

    /// <summary>
    /// The work of one broker session.
    /// </summary>
    internal sealed class HaSession : IAsyncDisposable
    {
        private readonly HaBridge _bridge;
        private readonly IMqttConnection _connection;
        private readonly Task _lost; // completes when the broker connection is lost
        private readonly CancellationToken _stop;
        private readonly CancellationTokenSource _end;
        private readonly SemaphoreSlim _publishing = new(1, 1);
        private readonly Channel<MqttInbound>? _commands;
        private readonly Channel<bool> _births = Channel.CreateBounded<bool>(1);
        private readonly HaState _state;
        private HaIdentity _identity;
        private Task? _commandTask;
        private long _lastBirthUs = long.MinValue / 2; // far in the past, and subtracting from it cannot overflow
        private long _republishAtUs = long.MinValue;

        internal HaSession(HaBridge bridge, IMqttConnection connection, Task lost, CancellationToken stop)
        {
            (_bridge, _connection, _lost, _stop) = (bridge, connection, lost, stop);
            _end = CancellationTokenSource.CreateLinkedTokenSource(stop);
            _identity = IdentityFor(bridge._status());
            _state = new HaState(bridge._clock, TimeSpan.FromSeconds(bridge._settings.HaStateIntervalS));
            if (bridge.Control)
            {
                _commands = Channel.CreateBounded<MqttInbound>(CommandQueue);
            }

            if (bridge.Discovery || bridge.Control)
            {
                connection.MessageReceived += OnMessage;
            }
        }

        // Names and topics for the dongles the status lists (several dongles only).
        private HaIdentity IdentityFor(JsonObject status) => new(_bridge._settings, _bridge._base,
            status["dongles"] is JsonArray list ? [.. list.OfType<JsonObject>().Select(d => d["id"]!.GetValue<string>())] : []);

        // Receive loop of the client: classify and enqueue, nothing else (never throws, never waits).
        private void OnMessage(MqttInbound message)
        {
            if (message.Topic == _identity.BirthTopic)
            {
                if (!message.Retain && !message.Oversize && message.Payload.AsSpan().SequenceEqual("online"u8))
                {
                    _births.Writer.TryWrite(true); // a live birth (a stored "online" is old news)
                }

                return;
            }

            if (_commands is not null && !_commands.Writer.TryWrite(message))
            {
                Interlocked.Increment(ref _bridge._dropped); // the queue is full: the commands before it are being executed
            }
        }

        /// <summary>
        /// First part of the announcement, before <c>availability = online</c>: removes entities that must not exist any more
        /// and publishes the discovery document.
        /// </summary>
        public async Task AnnounceDiscoveryAsync()
        {
            try
            {
                await AnnounceCoreAsync();
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException) && !_lost.IsCompleted)
            {
                // A broker that refuses or swallows the discovery messages must not keep the application offline and the frames
                // away: log, go on, the next announce tries again. A lost connection still ends the session.
                _bridge._log.LogWarning("Home Assistant discovery could not be published ({Reason}); it is retried at the next connect. Set ha_discovery = false to stop trying", ex.Message);
            }
        }

        // The removal and the document; the state file is written before the document so a cut inside it is still cleaned up later.
        private async Task AnnounceCoreAsync()
        {
            _identity = IdentityFor(_bridge._status());
            var remembered = _bridge._file.Read();
            if (!_bridge.Discovery)
            {
                if (remembered is not null)
                {
                    await ClearAsync(remembered.ConfigTopic); // discovery was switched off: remove what was published
                    _bridge._file.Delete();
                }

                return;
            }

            var wanted = new HaPublished(_identity.DiscoveryPrefix, _identity.NodeId, _bridge.Control, _identity.DongleIds);
            if (remembered is not null && (remembered.ConfigTopic != wanted.ConfigTopic || !remembered.SameEntitySet(wanted)))
            {
                await ClearAsync(remembered.ConfigTopic); // another device, or another entity set: Home Assistant forgets the old ones
            }

            _bridge._file.Write(wanted);
            await PublishDocumentAsync();
        }

        /// <summary>
        /// Second part, after the application is announced: subscriptions, the first state and the command task.
        /// </summary>
        public async Task StartAsync()
        {
            if (_bridge.Discovery)
            {
                await SubscribeAsync(_identity.BirthTopic, "the Home Assistant birth message");
            }

            if (_commands is not null)
            {
                foreach (var topic in CommandTopics())
                {
                    await SubscribeAsync(topic, "a command topic");
                }

                _commandTask = Task.Run(RunCommandsAsync);
            }

            await PublishStateAsync(true);
        }

        /// <summary>
        /// Called with every status check: republish after a birth message, publish the state when it is worth it.
        /// </summary>
        public async Task TickAsync()
        {
            if (!_bridge.Discovery)
            {
                return;
            }

            var now = _bridge._clock.NowUs();
            if (_births.Reader.TryRead(out _) && now - _lastBirthUs >= _bridge._options.HaBirthGap.TotalMicroseconds)
            {
                // Home Assistant restarted: it has forgotten the entities; answer after a small random delay
                _lastBirthUs = now;
                var delay = _bridge._options.HaRepublishDelay + TimeSpan.FromMilliseconds(Random.Shared.NextDouble() * _bridge._options.HaRepublishJitter.TotalMilliseconds);
                _republishAtUs = now + (long)delay.TotalMicroseconds;
            }

            if (_republishAtUs != long.MinValue && now >= _republishAtUs)
            {
                _republishAtUs = long.MinValue;
                _identity = IdentityFor(_bridge._status());
                await PublishDocumentAsync();
                await PublishStateAsync(true);
                return;
            }

            await PublishStateAsync(false);
        }

        /// <summary>
        /// Ends the command task (the connection itself is closed by its owner).
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await _end.CancelAsync();
            if (_commandTask is { } task)
            {
                try
                {
                    await task;
                }
                catch (OperationCanceledException)
                {
                    // the normal end of the task
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _bridge._log.LogWarning(ex, "the Home Assistant command task had failed");
                }
            }

            _end.Dispose();
        }

        // The command topics of the current setting: three, and one capture topic per dongle with several dongles.
        private IEnumerable<string> CommandTopics() =>
            new[] { _identity.CaptureSetTopic, _identity.RecordSetTopic, _identity.RecordNameSetTopic }
                .Concat(_identity.DongleIds.Select(_identity.DongleCaptureSetTopic));

        // A refused subscription is logged, never fatal (retained configs and the state still work).
        private async Task SubscribeAsync(string topic, string what)
        {
            if (!await LimitedAsync(ct => _connection.SubscribeAsync(topic, 1, ct)))
            {
                _bridge._log.LogWarning("the broker refused the subscription to {What} ({Topic}); check its access rules", what, topic);
            }
        }

        // The document of the current setting (retained, QoS 1).
        private Task PublishDocumentAsync() =>
            PublishAsync(_identity.ConfigTopic, HaDiscovery.Build(_identity, _bridge.Control, StudioInfo.Version), 1, true);

        // An empty retained message removes a device from Home Assistant.
        private Task ClearAsync(string configTopic) => PublishAsync(configTopic, "", 1, true);

        // Publishes the state when the gate allows it (or always when forced); serialised with the command task.
        private async Task PublishStateAsync(bool force)
        {
            if (!_bridge.Discovery)
            {
                return;
            }

            await _publishing.WaitAsync(_stop);
            try
            {
                var state = HaState.Build(_bridge._status(), _bridge._pending.Value, StudioInfo.Version);
                if (_state.Next(state, force) is { } text)
                {
                    await PublishAsync(_identity.StateTopic, text, 1, true);
                }
            }
            finally
            {
                _publishing.Release();
            }
        }

        // Every Home Assistant publish has a timeout; a stalled broker ends the session (TimeoutException) instead of hanging it.
        private Task PublishAsync(string topic, string payload, int qos, bool retain) =>
            LimitedAsync(async ct =>
            {
                await _connection.PublishAsync(topic, payload, qos, retain, ct);
                return true;
            });

        // Runs a broker call with the publish timeout. A timeout is reported as TimeoutException, not as OperationCanceledException
        // (which the publisher treats as "shutting down"); the end of the application still cancels as usual.
        private async Task<T> LimitedAsync<T>(Func<CancellationToken, Task<T>> call)
        {
            var timeout = _bridge._options.HaPublishTimeout;
            using var limit = new CancellationTokenSource(timeout);
            try
            {
                var work = call(limit.Token).WaitAsync(timeout, _stop);
                if (await Task.WhenAny(work, _lost) != work)
                {
                    _ = work.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // nobody waits for it any more
                    throw new IOException("the broker connection was lost");
                }

                return await work;
            }
            catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
            {
                throw new TimeoutException($"the broker did not answer in {timeout.TotalSeconds:0} s");
            }
        }

        // ---------------------------------------------------------------- commands

        // Takes messages one by one: parse strictly, execute, report, keep the minimum distance.
        private async Task RunCommandsAsync()
        {
            var executor = new HaCommandExecutor(_bridge._control!, _bridge._pending, _bridge._options.HaCommandTimeout, _bridge._clock, _bridge._log);
            await foreach (var message in _commands!.Reader.ReadAllAsync(_end.Token))
            {
                if (!HaCommandParser.TryParse(message, _identity, out var command, out var reason))
                {
                    _bridge.Rejected(message.Topic, reason!);
                    continue;
                }

                var result = await executor.ExecuteAsync(command!, _end.Token);
                Interlocked.Increment(ref _bridge._executed);
                await ReportAsync(result);
                await Task.Delay(_bridge._options.HaCommandSpacing, _end.Token);
            }
        }

        // Result message (not retained, QoS 0) and the new state at once; a failing broker is left to the session loop.
        private async Task ReportAsync(HaCommandResult result)
        {
            try
            {
                await PublishAsync(_identity.ResultTopic, result.ToJson(), 0, false);
                await PublishStateAsync(true);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _bridge._log.LogDebug(ex, "the result of a Home Assistant command could not be published");
            }
        }
    }
}
