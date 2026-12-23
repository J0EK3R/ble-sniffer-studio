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

    // Vendor remote-control advertising data (documented test vectors, kept as fixed bytes so the simulation does not
    // depend on the decoder it demonstrates): a 6 channel command, an 8 channel command in the service-list frame shape,
    // a 4 channel command and a connect datagram, then three CaDA RaceCar frames (revision 1 neutral and forward with
    // lights, revision 2 full forward). They are sent in turn, one per VendorEveryTicks ticks.
    private static readonly string[] VendorAdvertising =
    [
        "0201061bfff0ff6db643cf7e8f471184665938d17aaa34674a55bf15161718",
        "02011a1b03f908492247bac4bc2fef190aed39353c6d511213141516171819",
        "02010615ff00ff6db643cf7e8f4711a56659b851fa2a0b988f",
        "0201061bfff0ff6db643cf7e8f471148665938d17a65e6347f131415161718",
        "0201061bff00c2ee1bc8af9f3ccd42fb2f2086b66f608a038bec9f2b5add7f",
        "0201061bff00c2ee1bc8af9f3ccd42fb2f2086b66f608a038befd72b5aa49a",
        "02010613ff00c2bb111120b9764054d40054a2ccb892b0",
    ];

    private const int VendorEveryTicks = 5;

    // XN297L remote frames in turn, one per tick: a generic remote frame, then the documented example frames of the MK4.0
    // handset (bind, neutral control) and the SCM8 handset (bind, neutral control). RF channel, address in TX_ADDR order
    // and payload as written to the FIFO.
    private static readonly (int Channel, byte[] Address, byte[] Payload)[] XnSamples =
    [
        (-1, [0xC1, 0xC2, 0xC3, 0xC4, 0xC5], []),
        (11, [0x8C, 0x03, 0x4B, 0x44, 0x48], [0x43, 0xEB, 0x00, 0x00, 0x00]),
        (23, [0x8C, 0x6C, 0xDB, 0x6E, 0x0E], [0x43, 0xEB, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80]),
        (11, [0xE4, 0x83, 0x4A, 0x58, 0x34], [0x22, 0x5B, 0x00]),
        (16, [0xE4, 0x8C, 0x54, 0x56, 0x90], [0x22, 0x5B, 0x80, 0x80, 0x80, 0x80, 0x00, 0x04]),
    ];

    // Address of the simulated remote control (LSB first).
    private static readonly byte[] VendorAddress = [0x5E, 0x4D, 0x3C, 0x2B, 0x1A, 0x0F];

    private readonly SimulatedDongle _dongle;
    private readonly bool _requireFollow;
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
    /// <param name="dongle">The dongle the traffic is emitted from.</param>
    /// <param name="interval">Time between ticks (default 100 ms).</param>
    /// <param name="requireFollow">Play the simulated connection only while the dongle follows a device (several dongle
    /// simulations: otherwise every dongle would report the same connection).</param>
    public SimulatedTraffic(SimulatedDongle dongle, TimeSpan? interval = null, bool requireFollow = false)
    {
        _dongle = dongle;
        _requireFollow = requireFollow;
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

    // One tick: three advertising packets in BLE mode, one remote frame (next sample of the cycle) in XN297L mode.
    private void EmitTick()
    {
        var nowUs = _clock.ElapsedTicks * 1_000_000 / Stopwatch.Frequency;
        var t = _dongle.DeviceTime(nowUs); // the dongle's own clock; it wraps like the real one
        _tick++;
        if (_dongle.Mode == "ble")
        {
            if (!_requireFollow || _dongle.Follow != "off")
            {
                PlayConnection(nowUs);
            }

            var channels = _dongle.AdvChannels; // a dongle only hears the channels it listens on
            for (var i = 0; i < Advertisers.Length; i++)
            {
                var (addr, data, header) = Advertisers[i];
                byte[] payload = [.. addr, .. data];
                var hex = "D6BE898E" + header.ToString("X2") + payload.Length.ToString("X2") + Convert.ToHexString(payload) + "ABCDEF";
                _dongle.EmitBle(t + i, channels[(_tick + i) % channels.Count], -45 - 8 * i - _tick % 5, 0x01, 0, hex);
            }

            if (_tick % VendorEveryTicks == 0)
            {
                EmitVendorAdvertising(t + Advertisers.Length);
            }
        }
        else
        {
            var (channel, address, sample) = XnSamples[_tick % XnSamples.Length];
            byte[] payload = sample.Length > 0 ? sample : [0x7D, (byte)_tick, 0x34, 0x88, 0x88, 0x88];
            _dongle.EmitXn(t, channel >= 0 ? channel : 2 + 24 * (_tick % 3), -55, address, payload);
        }
    }

    // One advertising packet (ADV_NONCONN_IND) of the simulated remote control, cycling through the sample frames.
    private void EmitVendorAdvertising(long t)
    {
        byte[] payload = [.. VendorAddress, .. Convert.FromHexString(VendorAdvertising[_tick / VendorEveryTicks % VendorAdvertising.Length])];
        var hex = "D6BE898E" + "42" + payload.Length.ToString("X2") + Convert.ToHexString(payload) + "ABCDEF";
        _dongle.EmitBle(t, _dongle.AdvChannels.Contains(38) ? 38 : _dongle.AdvChannels[0], -52, 0x01, 0, hex);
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
