// Simulated sniffer dongle (port of tests/fakes/fake_dongle.py): implements the firmware's text protocol behind
// ISerialOpener, so the whole application can run and be tested without hardware (tests, --simulate, UI demos).
//
// SimulatedDongle is the "device": it survives unplug / replug and keeps the list of received commands (Sent). Open()
// creates a fresh serial session whose mode is reset to xn297l like the real firmware does when a host opens the
// port. Lines flow in stream order through one queue, so OK answers and emitted packets keep their relative order
// exactly as on the real USB port.

using System.Collections.Concurrent;
using System.Text;
using BleSnifferStudio.Link;
using BleSnifferStudio.Protocol;

namespace BleSnifferStudio.Simulation;

/// <summary>
/// The simulated device.
/// </summary>
public sealed partial class SimulatedDongle : ISerialOpener
{
    private readonly object _lock = new();
    private readonly List<string> _sent = [];
    private SimSession? _session;

    /// <summary>
    /// Creates a dongle with the given firmware version string.
    /// </summary>
    public SimulatedDongle(string version = "2.1.0") => Version = version;

    /// <summary>
    /// Firmware version reported by <c>info</c>.
    /// </summary>
    public string Version { get; set; }

    /// <summary>
    /// False while "unplugged": opening fails and open sessions break.
    /// </summary>
    public bool Plugged { get; private set; } = true;

    /// <summary>
    /// True: never answer commands (tests the command timeout).
    /// </summary>
    public volatile bool Silent;

    /// <summary>
    /// Current firmware mode ("xn297l" or "ble").
    /// </summary>
    public string Mode { get; private set; } = "xn297l";

    /// <summary>
    /// True between <c>start</c> and <c>stop</c>.
    /// </summary>
    public bool Running { get; private set; }

    /// <summary>
    /// Value of the last accepted <c>bfollow</c> command.
    /// </summary>
    public string Follow { get; private set; } = "off";

    /// <summary>
    /// Advertising channels the dongle listens on (value of the last accepted <c>bch</c> command; 37, 38, 39 by default).
    /// </summary>
    public IReadOnlyList<int> AdvChannels { get; private set; } = [37, 38, 39];

    /// <summary>
    /// Capability tokens the <c>info</c> line reports (<c>caps=</c>); <c>uf2boot</c> makes <c>bootloader uf2</c> work.
    /// </summary>
    public string Caps { get; set; } = "ble";

    /// <summary>
    /// USB serial number the simulated port reports (null = none).
    /// </summary>
    public string? Serial { get; init; }

    /// <summary>
    /// Offset of this dongle's free running clock against the air time, in microseconds (every real dongle has its own).
    /// </summary>
    public long ClockOffsetUs { get; init; }

    /// <summary>
    /// Speed error of this dongle's clock in parts per million (positive = runs fast).
    /// </summary>
    public double ClockPpm { get; init; }

    /// <summary>
    /// The 32 bit device time (wraps like the firmware's counter) this dongle shows at the air time <paramref name="airUs"/>.
    /// </summary>
    public long DeviceTime(long airUs) => (long)((airUs + ClockOffsetUs) * (1 + ClockPpm / 1_000_000)) & 0xFFFFFFFFL;

    /// <summary>
    /// Number of successful opens.
    /// </summary>
    public int Opens { get; private set; }

    /// <summary>
    /// Every command line received so far, in order (a snapshot).
    /// </summary>
    public IReadOnlyList<string> Sent
    {
        get
        {
            lock (_lock)
            {
                return [.. _sent];
            }
        }
    }

    /// <inheritdoc />
    public ISerialTransport Open(string port)
    {
        lock (_lock)
        {
            if (!Reachable)
            {
                throw new IOException($"could not open port {port}: not found");
            }

            Opens++;
            Mode = "xn297l";
            Running = false;
            AdvChannels = [37, 38, 39];
            Follow = "off";
            _session = new SimSession(this);
            return _session;
        }
    }

    /// <summary>
    /// Puts a raw line into the stream of the open session (dropped if nobody has the port open).
    /// </summary>
    public void Emit(string line)
    {
        SimSession? session;
        lock (_lock)
        {
            session = _session;
        }

        session?.Enqueue(line);
    }

    /// <summary>
    /// Emits a <c>B</c> line; <paramref name="hexData"/> is as the firmware prints it.
    /// </summary>
    public void EmitBle(long tUs, int channel, int rssi, int flags, int evt, string hexData, int phy = 1) =>
        Emit($"B {tUs} {channel} {rssi} {phy} {flags:X2} {evt} {hexData}");

    /// <summary>
    /// Emits a <c>P</c> line with a correctly scrambled XN297L frame (promiscuous: with preamble).
    /// </summary>
    public void EmitXn(long tUs, int channel, int rssi, byte[] txAddr, byte[] payload, bool promiscuous = true) =>
        Emit($"P {tUs} {channel} {rssi} {Convert.ToHexString(Xn297l.EncodeFrame(txAddr, payload, true, promiscuous))}");

    /// <summary>
    /// Removes the dongle: reads and writes throw, opening fails.
    /// </summary>
    public void Unplug() => Plugged = false;

    /// <summary>
    /// Plugs the dongle in again (the link reconnects by itself).
    /// </summary>
    public void Replug() => Plugged = true;

    private bool IsOld => System.Version.TryParse(Version, out var v) && v < DongleLink.FirmwareMinVersion;

    // Processes one command line and queues the answer.
    private void Handle(SimSession session, string line)
    {
        lock (_lock)
        {
            _sent.Add(line);
        }

        if (Silent)
        {
            return;
        }

        List<string> extra;
        try
        {
            extra = Execute(line);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
        {
            session.Enqueue($"E {ex.Message}");
            return;
        }

        foreach (var l in extra)
        {
            session.Enqueue(l);
        }

        session.Enqueue("OK");
        StartPendingBootloader(); // after the OK: the answer is on the wire before the dongle resets
    }

    // Runs one command; returns extra lines to print before OK; throws for an "E" answer.
    private List<string> Execute(string line)
    {
        var space = line.IndexOf(' ');
        var cmd = space < 0 ? line : line[..space];
        var arg = space < 0 ? "" : line[(space + 1)..].Trim();
        switch (cmd)
        {
            case "stop":
                Running = false;
                break;
            case "start":
                Running = true;
                break;
            case "info":
                return [$"I version={Version} sync=710F55 len=39 ch=2,26,80 dwell=300 rate=nrf1m state={(Running ? "running" : "stopped")} mode={Mode} caps={Caps}"];
            case "mode":
                if (arg is not ("xn297l" or "ble") || (arg == "ble" && IsOld))
                {
                    throw new ArgumentException("unknown mode");
                }

                Mode = arg;
                Running = false;
                break;
            case "sync":
                if (Convert.FromHexString(arg).Length is < 3 or > 5)
                {
                    throw new ArgumentException("sync must be 3..5 bytes");
                }

                break;
            case "len":
                if (int.Parse(arg) is < 1 or > 250)
                {
                    throw new ArgumentException("len out of range");
                }

                break;
            case "ch":
                Xn297l.ParseChannels(arg);
                break;
            case "dwell" or "bdwell":
                if (int.Parse(arg) is < 0 or > 60000)
                {
                    throw new ArgumentException("dwell out of range");
                }

                break;
            case "rate":
                if (!Xn297l.Rates.ContainsKey(arg))
                {
                    throw new ArgumentException("unknown rate");
                }

                break;
            case "bch":
                AdvChannels = Xn297l.ParseAdvHop(arg);
                break;
            case "brssi":
                Xn297l.ParseRssi(arg);
                break;
            case "badv" or "brsp" or "bconn":
                if (arg is not ("on" or "off"))
                {
                    throw new ArgumentException("on or off expected");
                }

                break;
            case "bfollow":
                if (IsOld)
                {
                    throw new ArgumentException("unknown command");
                }

                Follow = Xn297l.ParseFollow(arg);
                break;
            case "bootloader" when Caps.Split(',').Contains("uf2boot"):
                RequestBootloader(arg);
                break;
            default:
                throw new ArgumentException("unknown command");
        }

        return [];
    }

    // One open serial connection.
    private sealed class SimSession(SimulatedDongle dongle) : ISerialTransport
    {
        private readonly BlockingCollection<string> _lines = [];
        private readonly Queue<byte> _pendingBytes = new();
        private readonly StringBuilder _commandBuffer = new();
        private volatile bool _closed;

        public void Enqueue(string line)
        {
            if (!_closed)
            {
                _lines.Add(line);
            }
        }

        private void Check()
        {
            if (_closed || !dongle.Reachable)
            {
                throw new IOException("device disconnected");
            }
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            Check();
            if (_pendingBytes.Count == 0)
            {
                // behaves like a port with a read timeout: nothing arrives -> 0 after a short wait
                if (!_lines.TryTake(out var line, 50))
                {
                    return 0;
                }

                Check();
                foreach (var b in Encoding.ASCII.GetBytes(line + "\n"))
                {
                    _pendingBytes.Enqueue(b);
                }
            }

            var n = 0;
            while (n < count && _pendingBytes.Count > 0)
            {
                buffer[offset + n++] = _pendingBytes.Dequeue();
            }

            return n;
        }

        public void Write(ReadOnlySpan<byte> data)
        {
            Check();
            _commandBuffer.Append(Encoding.ASCII.GetString(data));
            string text;
            while ((text = _commandBuffer.ToString()).Contains('\n'))
            {
                var end = text.IndexOf('\n');
                _commandBuffer.Remove(0, end + 1);
                dongle.Handle(this, text[..end].Trim());
            }
        }

        public bool IsOpen => !_closed;

        public void Close() => _closed = true;

        public void Dispose() => Close();
    }
}
