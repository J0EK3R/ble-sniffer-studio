// Synthetic traffic for the simulated dongle: a few advertisers and, from time to time, a complete connection (see
// ConnectionScenario) in BLE mode, and one remote control in XN297L mode.
// Used by the --simulate flag, demos and the UI development; tests drive the dongle explicitly instead.

using System.Diagnostics;

namespace BleSnifferStudio.Simulation;

/// <summary>
/// Periodically emits packets from the simulated dongle while it is running (between start and stop). The simulated
/// connection repeats every few seconds; every second connection is a reconnect that skips discovery and pairing.
/// </summary>
public sealed class SimulatedTraffic : IAsyncDisposable
{
    // Advertisers: address bytes LSB first, advertising data (flags + complete name), PDU header byte 0.
    private static readonly (byte[] Addr, byte[] Data, byte Header)[] Advertisers =
    [
        ([0x66, 0x55, 0x44, 0x33, 0x22, 0x11], [2, 1, 6, 11, 9, .. "Sim Beacon"u8], 0x40),
        ([0xBB, 0xAA, 0x99, 0x88, 0x77, 0x66], [2, 1, 6, 9, 9, .. "Sim Lamp"u8], 0x00),
        ([0x01, 0x02, 0x03, 0x04, 0x05, 0x06], [2, 1, 6], 0x42),
    ];

    private readonly SimulatedDongle _dongle;
    private readonly TimeSpan _interval;
    private readonly CancellationTokenSource _cts = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Task? _task;
    private int _tick;
    private IReadOnlyList<ScenarioLine>? _session; // connection being played
    private int _sessionIndex;
    private long _sessionStartUs;
    private int _sessionCount;
    private int _nextSessionTick = 5;

    /// <summary>
    /// Creates the generator (call <see cref="Start"/> to run it).
    /// </summary>
    public SimulatedTraffic(SimulatedDongle dongle, TimeSpan? interval = null)
    {
        _dongle = dongle;
        _interval = interval ?? TimeSpan.FromMilliseconds(100);
    }

    /// <summary>
    /// Starts the background loop.
    /// </summary>
    public void Start() => _task = Task.Run(RunAsync);

    private async Task RunAsync()
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token))
            {
                if (_dongle.Running)
                {
                    EmitTick();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }

    // One tick: three advertising packets in BLE mode, one remote frame in XN297L mode.
    private void EmitTick()
    {
        var nowUs = _clock.ElapsedTicks * 1_000_000 / Stopwatch.Frequency;
        var t = nowUs & 0xFFFFFFFFL; // device time wraps like the real one
        _tick++;
        if (_dongle.Mode == "ble")
        {
            PlayConnection(nowUs);
            for (var i = 0; i < Advertisers.Length; i++)
            {
                var (addr, data, header) = Advertisers[i];
                byte[] payload = [.. addr, .. data];
                var hex = "D6BE898E" + header.ToString("X2") + payload.Length.ToString("X2") + Convert.ToHexString(payload) + "ABCDEF";
                _dongle.EmitBle(t + i, 37 + (_tick + i) % 3, -45 - 8 * i - _tick % 5, 0x01, 0, hex);
            }
        }
        else
        {
            byte[] payload = [0x7D, (byte)_tick, 0x34, 0x88, 0x88, 0x88];
            _dongle.EmitXn(t, 2 + 24 * (_tick % 3), -55, [0xC1, 0xC2, 0xC3, 0xC4, 0xC5], payload);
        }
    }

    // Starts a connection when it is due and emits the lines whose time has come.
    private void PlayConnection(long nowUs)
    {
        if (_session is null && _tick >= _nextSessionTick)
        {
            var first = _sessionCount % 2 == 0; // first connection: discovery and pairing; the next one reuses the learned handles
            var options = new ConnectionScenarioOptions
            {
                AccessAddress = (0x50655A21u + (uint)_sessionCount).ToString("X8"), Discovery = first, Pairing = first, Losses = first,
            };
            _session = ConnectionScenario.Build(options, nowUs);
            _sessionIndex = 0;
            _sessionStartUs = nowUs;
        }

        if (_session is null)
        {
            return;
        }

        while (_sessionIndex < _session.Count && _session[_sessionIndex].AtUs <= nowUs - _sessionStartUs)
        {
            _dongle.Emit(_session[_sessionIndex++].Line);
        }

        if (_sessionIndex >= _session.Count)
        {
            _session = null;
            _sessionCount++;
            _nextSessionTick = _tick + 60; // a pause before the next connection
        }
    }

    /// <summary>
    /// Stops the background loop.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_task is not null)
        {
            await _task;
        }
    }
}
