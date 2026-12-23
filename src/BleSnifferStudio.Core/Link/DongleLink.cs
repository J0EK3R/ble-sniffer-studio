// Serial link to the sniffer dongle: reader thread, command/answer matching, automatic reconnect (port of serial_link.py).
//
// Concurrency
//  * supervisor - an async loop: opens the port, starts the reader, performs the handshake (stop, info), calls
//    OnConnect (the engine re-applies its configuration there), then waits until the reader dies (unplugged dongle)
//    and starts over after a back-off delay.
//  * reader - one dedicated thread per open port. Reads bytes, splits lines; OK / "E <text>" complete the single
//    command in flight, every other line goes to the line callback together with the host arrival time. It never
//    waits for anything but the serial port. (A thread with a read timeout is used instead of async reads because
//    System.IO.Ports cancellation is unreliable.)
//  * any caller may use CommandAsync; one command is in flight at a time.
// The reader owns the port: other threads close it through a guarded call that is abandoned after a timeout, because
// closing a USB CDC port from another thread can hang on Windows after an unplug.

using System.Text;
using BleSnifferStudio.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BleSnifferStudio.Link;

/// <summary>
/// The dongle answered "E &lt;text&gt;" or the link is down.
/// </summary>
public class DongleException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// No dongle is connected.
/// </summary>
public sealed class LinkDownException(string message, Exception? inner = null) : DongleException(message, inner);

/// <summary>
/// The dongle did not answer a command in time.
/// </summary>
public sealed class DongleTimeoutException(string message) : DongleException(message);

/// <summary>
/// Link states as reported in <c>status.link</c>.
/// </summary>
public static class LinkStates
{
    /// <summary>
    /// Port open and handshake done.
    /// </summary>
    public const string Connected = "connected";

    /// <summary>
    /// No port open; the supervisor retries.
    /// </summary>
    public const string Disconnected = "disconnected";

    /// <summary>
    /// Port given back on request; no reconnect until re-acquired.
    /// </summary>
    public const string Released = "released";
}

/// <summary>
/// Timing and callback parameters of the link.
/// </summary>
public sealed class DongleLinkOptions
{
    /// <summary>
    /// Delay before the first reconnect attempt.
    /// </summary>
    public TimeSpan RetryInitial { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Upper bound of the reconnect delay.
    /// </summary>
    public TimeSpan RetryMax { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Time to wait for the answer of one command.
    /// </summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Splits a byte stream into text lines (LF or CRLF), tolerating partial lines and overlong garbage.
/// </summary>
public sealed class LineSplitter
{
    /// <summary>
    /// Lines longer than this are dropped as garbage.
    /// </summary>
    public const int MaxLineBytes = 4096;

    private readonly List<byte> _buffer = [];
    private bool _discarding;

    /// <summary>
    /// Feeds bytes and returns the complete non-empty lines they finished.
    /// </summary>
    public IEnumerable<string> Feed(ReadOnlySpan<byte> bytes)
    {
        var lines = new List<string>();
        foreach (var b in bytes)
        {
            if (b == (byte)'\n')
            {
                if (!_discarding)
                {
                    var line = Encoding.ASCII.GetString([.. _buffer]).Trim();
                    if (line.Length > 0)
                    {
                        lines.Add(line);
                    }
                }

                _buffer.Clear();
                _discarding = false;
            }
            else if (!_discarding)
            {
                _buffer.Add(b);
                if (_buffer.Count > MaxLineBytes)
                {
                    _buffer.Clear();
                    _discarding = true; // skip the rest of this garbage line
                }
            }
        }

        return lines;
    }
}

/// <summary>
/// Owns the serial port: connect, read, reconnect, command/answer.
/// </summary>
public sealed class DongleLink
{
    /// <summary>
    /// First firmware version with <c>mode ble</c> and <c>bfollow</c>.
    /// </summary>
    public static readonly Version FirmwareMinVersion = new(2, 1, 0);

    private readonly ISerialOpener _opener;
    private readonly Func<string> _portSelector;
    private readonly Action<string, long> _onLine;
    private readonly IClock _clock;
    private readonly DongleLinkOptions _options;
    private readonly ILogger _log;

    private readonly CancellationTokenSource _stopped = new();
    private readonly SemaphoreSlim _wake = new(0, 1); // interrupts waits (release / stop), auto-reset
    private readonly SemaphoreSlim _cmdLock = new(1, 1); // one command in flight
    private readonly object _stateLock = new();
    private volatile Session? _session;
    private volatile Pending? _pending;
    private volatile bool _released;
    private Task? _supervisor;
    private string _state = LinkStates.Disconnected;
    private int _connections;

    // The command currently waiting for its answer; Tcs result null = OK, text = "E" text or failure.
    private sealed class Pending
    {
        public TaskCompletionSource<string?> Tcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // One open port with its reader thread.
    private sealed class Session(ISerialTransport transport)
    {
        public ISerialTransport Transport { get; } = transport;
        public TaskCompletionSource ReaderDead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Thread? Reader { get; set; }
    }

    /// <summary>
    /// Creates the link (not started yet).
    /// </summary>
    /// <param name="opener">Opens the serial port.</param>
    /// <param name="portSelector">Chooses the port name before every connection attempt.</param>
    /// <param name="onLine">Receives every line that is not a command answer, with the host arrival time in UTC microseconds.</param>
    /// <param name="clock">Time source for the arrival times.</param>
    /// <param name="options">Timing parameters.</param>
    /// <param name="log">Logger (optional).</param>
    public DongleLink(ISerialOpener opener, Func<string> portSelector, Action<string, long> onLine, IClock clock,
        DongleLinkOptions? options = null, ILogger? log = null)
    {
        _opener = opener;
        _portSelector = portSelector;
        _onLine = onLine;
        _clock = clock;
        _options = options ?? new DongleLinkOptions();
        _log = log ?? NullLogger.Instance;
    }

    /// <summary>
    /// Raised (on an arbitrary thread) when the link state changes.
    /// </summary>
    public event Action<string>? StateChanged;

    /// <summary>
    /// Called after every successful handshake; the engine pushes its desired configuration here.
    /// </summary>
    public Func<Task>? OnConnect { get; set; }

    /// <summary>
    /// Current state (<see cref="LinkStates"/>).
    /// </summary>
    public string State
    {
        get
        {
            lock (_stateLock)
            {
                return _state;
            }
        }
    }

    /// <summary>
    /// Name of the port in use (or the last one tried).
    /// </summary>
    public string? Port { get; private set; }

    /// <summary>
    /// Fields of the last <c>I version=...</c> line of the dongle.
    /// </summary>
    public IReadOnlyDictionary<string, string> Info { get; private set; } = new Dictionary<string, string>();

    /// <summary>
    /// Last connection problem, cleared on a successful handshake.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Number of reconnects after the first connection.
    /// </summary>
    public int Reconnects { get; private set; }

    /// <summary>
    /// Firmware version reported by the dongle.
    /// </summary>
    public string? FwVersion => Info.TryGetValue("version", out var v) ? v : null;

    /// <summary>
    /// Capability tokens of the firmware (<c>caps=ble,uf2boot</c>); empty when the dongle reports none. Tokens, never the
    /// whole string, are compared.
    /// </summary>
    public IReadOnlyList<string> Caps =>
        Info.TryGetValue("caps", out var v) ? [.. v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] : [];

    /// <summary>
    /// True if the firmware understands <c>bootloader uf2</c> (capability <c>uf2boot</c>).
    /// </summary>
    public bool SupportsBootloaderCommand => Caps.Contains("uf2boot", StringComparer.Ordinal);

    /// <summary>
    /// True if the firmware supports BLE sniffing and connection following.
    /// </summary>
    public bool FwOk => FwVersion is { } v && Version.TryParse(v, out var parsed) && parsed >= FirmwareMinVersion;

    /// <summary>
    /// Starts the supervisor (returns immediately; the dongle may be absent).
    /// </summary>
    public void Start() => _supervisor = Task.Run(SuperviseAsync);

    /// <summary>
    /// Stops all threads and closes the port (best effort <c>stop</c> command first).
    /// </summary>
    public async Task CloseAsync()
    {
        if (State == LinkStates.Connected)
        {
            try
            {
                await CommandAsync("stop");
            }
            catch (Exception ex) when (ex is DongleException or OperationCanceledException)
            {
                // the dongle may already be gone
            }
        }

        _stopped.Cancel();
        Wake();
        await DropPortAsync();
        if (_supervisor is not null)
        {
            await Task.WhenAny(_supervisor, Task.Delay(TimeSpan.FromSeconds(5)));
        }
    }

    /// <summary>
    /// Gives the port back (for Wireshark); no reconnect until <see cref="Reacquire"/>.
    /// </summary>
    public async Task ReleaseAsync()
    {
        _released = true;
        await DropPortAsync();
        SetState(LinkStates.Released);
    }

    /// <summary>
    /// Takes the port again after <see cref="ReleaseAsync"/>.
    /// </summary>
    public void Reacquire()
    {
        _released = false;
        Wake();
    }

    /// <summary>
    /// Sends one command and waits for <c>OK</c>; throws <see cref="DongleException"/> on <c>E</c>.
    /// </summary>
    public async Task CommandAsync(string cmd, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        await _cmdLock.WaitAsync(ct);
        try
        {
            var session = _session ?? throw new LinkDownException("dongle is not connected");
            var pending = new Pending();
            _pending = pending;
            try
            {
                try
                {
                    session.Transport.Write(Encoding.ASCII.GetBytes(cmd + "\n"));
                }
                catch (Exception ex)
                {
                    throw new LinkDownException($"cannot write to the dongle: {ex.Message}", ex);
                }

                string? error;
                try
                {
                    error = await pending.Tcs.Task.WaitAsync(timeout ?? _options.CommandTimeout, ct);
                }
                catch (TimeoutException)
                {
                    throw new DongleTimeoutException($"no answer from dongle for '{cmd}'");
                }

                if (error is not null)
                {
                    throw new DongleException($"dongle rejected '{cmd}': {error}");
                }
            }
            finally
            {
                _pending = null;
            }
        }
        finally
        {
            _cmdLock.Release();
        }
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // already signalled
        }
    }

    private void SetState(string state)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = state != _state;
            _state = state;
        }

        if (changed)
        {
            StateChanged?.Invoke(state);
        }
    }

    // Closes the serial object (unblocks and ends the reader); abandons the call if the OS hangs.
    private async Task DropPortAsync()
    {
        var session = Interlocked.Exchange(ref _session, null);
        if (session is null)
        {
            return;
        }

        var close = Task.Run(() =>
        {
            try
            {
                session.Transport.Close();
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "closing the serial port failed");
            }
        });
        if (await Task.WhenAny(close, Task.Delay(TimeSpan.FromSeconds(2))) != close)
        {
            _log.LogWarning("closing the serial port did not finish; the handle is abandoned");
        }
    }

    // Connect, serve, reconnect - until closed.
    private async Task SuperviseAsync()
    {
        var delay = _options.RetryInitial;
        var ct = _stopped.Token;
        while (!ct.IsCancellationRequested)
        {
            if (_released)
            {
                await WaitWakeAsync(Timeout.InfiniteTimeSpan, ct);
                continue;
            }

            try
            {
                await ServeOnceAsync(ct);
                delay = _options.RetryInitial;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                LastError = ex.Message; // any failure means: try again later
                _log.LogWarning("dongle link: {Message}", ex.Message);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, _options.RetryMax.Ticks));
            }
            catch (OperationCanceledException)
            {
                break;
            }

            SetState(_released ? LinkStates.Released : LinkStates.Disconnected);
            if (!ct.IsCancellationRequested && !_released)
            {
                await WaitWakeAsync(delay, ct); // back-off before the next attempt (woken by close/release)
            }
        }
    }

    private async Task WaitWakeAsync(TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            await _wake.WaitAsync(timeout, ct);
        }
        catch (OperationCanceledException)
        {
            // closing: the loop condition ends the supervisor
        }
    }

    // One connection: open, handshake, wait until the port dies.
    private async Task ServeOnceAsync(CancellationToken ct)
    {
        Port = _portSelector();
        var port = Port;
        var transport = await Task.Run(() => _opener.Open(port), ct);
        var session = new Session(transport);
        _session = session;
        session.Reader = new Thread(() => ReadLoop(session)) { Name = "dongle-reader", IsBackground = true };
        session.Reader.Start();
        try
        {
            await CommandAsync("stop", ct: ct);
            await CommandAsync("info", ct: ct);
            LastError = null;
            _connections++;
            Reconnects = _connections - 1;
            SetState(LinkStates.Connected);
            await RunOnConnectAsync();
            await Task.WhenAny(session.ReaderDead.Task, Task.Delay(Timeout.Infinite, ct)).ConfigureAwait(false);
        }
        finally
        {
            await DropPortAsync();
            await Task.Run(() => session.Reader.Join(TimeSpan.FromSeconds(2)));
        }
    }

    private async Task RunOnConnectAsync()
    {
        if (OnConnect is null)
        {
            return;
        }

        try
        {
            await OnConnect();
        }
        catch (Exception ex)
        {
            // a failing configuration must not drop the link
            _log.LogError(ex, "applying the configuration after connect failed");
        }
    }

    // Reader thread: split the stream into command answers and data lines.
    private void ReadLoop(Session session)
    {
        var buffer = new byte[4096];
        var splitter = new LineSplitter();
        try
        {
            while (ReferenceEquals(_session, session))
            {
                var n = session.Transport.Read(buffer, 0, buffer.Length);
                if (n <= 0)
                {
                    continue;
                }

                foreach (var line in splitter.Feed(buffer.AsSpan(0, n)))
                {
                    Dispatch(line, _clock.NowUs());
                }
            }
        }
        catch (Exception ex)
        {
            // unplugged dongle, closed port
            if (ReferenceEquals(_session, session))
            {
                LastError = $"serial port failed: {ex.Message}";
            }
        }
        finally
        {
            session.ReaderDead.TrySetResult();
            _pending?.Tcs.TrySetResult("link went down");
        }
    }

    // Routes one line: command answer, "I version" info, or data for the engine.
    private void Dispatch(string line, long rxUs)
    {
        var pending = _pending;
        if (pending is not null && (line == "OK" || line.StartsWith("E ", StringComparison.Ordinal)))
        {
            pending.Tcs.TrySetResult(line == "OK" ? null : line[2..]);
            return;
        }

        if (line.StartsWith("I version=", StringComparison.Ordinal))
        {
            Info = LineProtocol.ParseInfoLine(line) ?? new Dictionary<string, string>();
            return;
        }

        _onLine(line, rxUs);
    }
}
