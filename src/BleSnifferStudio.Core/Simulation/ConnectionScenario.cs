// A synthetic BLE connection for the simulated dongle: CONNECT_IND, connection events with link layer packets, a full
// GATT discovery, reads and writes, notifications, optional pairing with encrypted traffic, and the end of the connection.
//
// The scenario is generated as firmware text lines ("B ..." packets and "I conn ..." events) with the times at which
// they are due, so tests can emit them at once and the demo traffic can play them in real time. All addresses, names
// and payloads are made up; the "vendor" service uses UUID AE3A and carries a session of the documented ASCII hub
// protocol (handshake, version, speed, position).

using System.Globalization;
using System.Text;

namespace BleSnifferStudio.Simulation;

/// <summary>
/// Which parts the generated connection contains.
/// </summary>
public sealed record ConnectionScenarioOptions
{
    /// <summary>
    /// Access address of the connection (8 hex digits, display order).
    /// </summary>
    public string AccessAddress { get; init; } = "50655A21";

    /// <summary>
    /// Run the full GATT discovery (off: a reconnect that relies on handles learned earlier).
    /// </summary>
    public bool Discovery { get; init; } = true;

    /// <summary>
    /// Pairing, LL encryption start and encrypted traffic before the end.
    /// </summary>
    public bool Pairing { get; init; } = true;

    /// <summary>
    /// A slave packet that is repeated (retransmission) and a missed connection event.
    /// </summary>
    public bool Losses { get; init; } = true;

    /// <summary>
    /// Connection interval in 1.25 ms units.
    /// </summary>
    public int Interval { get; init; } = 24;
}

/// <summary>
/// One line of firmware output and the time (microseconds after the scenario start) it is due.
/// </summary>
/// <param name="AtUs">Due time relative to the start.</param>
/// <param name="Line">The line as the firmware prints it.</param>
public sealed record ScenarioLine(long AtUs, string Line);

/// <summary>
/// Generator of the synthetic connection.
/// </summary>
public sealed class ConnectionScenario
{
    private const int MaxFragment = 27; // LL payload without data length extension
    private const string Initiator = "F00D00000002"; // display order, random static
    private const string Advertiser = "C0DE00000001";

    private readonly ConnectionScenarioOptions _o;
    private readonly long _baseUs;
    private readonly List<ScenarioLine> _lines = [];
    private readonly List<(int Llid, byte[] Payload)>[] _queues = [[], []];
    private readonly int[] _sn = [0, 0];
    private readonly int[] _nesn = [0, 0];
    private readonly uint _aa;
    private int _event;
    private long _clockUs;
    private bool _encrypted;
    private uint _noise = 0x1234567;

    private ConnectionScenario(ConnectionScenarioOptions options, long baseUs)
    {
        _o = options;
        _baseUs = baseUs;
        _aa = uint.Parse(options.AccessAddress, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Name the simulated peripheral reports for its Device Name characteristic.
    /// </summary>
    public const string DeviceName = "Sim Hub";

    /// <summary>
    /// Builds the lines of one connection. <paramref name="deviceTimeUs"/> is the device time of the CONNECT_IND.
    /// </summary>
    public static IReadOnlyList<ScenarioLine> Build(ConnectionScenarioOptions options, long deviceTimeUs)
    {
        var s = new ConnectionScenario(options, deviceTimeUs);
        s.Run();
        return s._lines;
    }

    // ------------------------------------------------------------------ the story

    private void Run()
    {
        ConnectInd();
        Flush();
        Control(0, [0x0C, 0x09, 0x59, 0x00, 0x01, 0x00]); // LL_VERSION_IND
        Flush();
        Control(1, [0x0C, 0x09, 0x59, 0x00, 0x02, 0x00]);
        Flush();
        Att(0, [0x02, 0xF7, 0x00]); // Exchange MTU
        Att(1, [0x03, 0xF7, 0x00]);
        if (_o.Discovery)
        {
            Discovery();
        }

        Att(0, [0x0A, 0x03, 0x00]); // Read Device Name
        Att(1, [0x0B, .. Encoding.ASCII.GetBytes(DeviceName)]);
        Att(0, [0x12, 0x0F, 0x00, 0x01, 0x00]); // enable notifications (CCCD of the vendor notify characteristic)
        Att(1, [0x13]);
        VendorTraffic();
        Att(0, [0x0A, 0x30, 0x00]); // Read of a handle that does not exist
        Att(1, [0x01, 0x0A, 0x30, 0x00, 0x01]);
        if (_o.Pairing)
        {
            Pairing();
        }

        Control(0, [0x02, 0x13]); // LL_TERMINATE_IND, remote user terminated connection
        Flush();
        Info($"I conn lost reason=terminate evt={_event} t={Device(_clockUs)}", _clockUs + 200);
    }

    private void ConnectInd()
    {
        var llData = new List<byte>();
        llData.AddRange(BitConverter.GetBytes(_aa));
        llData.AddRange([0x56, 0x34, 0x12]); // CRC init
        llData.Add(3); // transmit window size
        llData.AddRange([0x00, 0x00]); // transmit window offset
        llData.AddRange(BitConverter.GetBytes((ushort)_o.Interval));
        llData.AddRange([0x00, 0x00]); // latency
        llData.AddRange(BitConverter.GetBytes((ushort)200)); // supervision timeout 2 s
        llData.AddRange([0xFF, 0xFF, 0xFF, 0xFF, 0x1F]); // channel map
        llData.Add(0xA7); // hop 7, SCA 5
        byte[] payload = [.. Reversed(Initiator), .. Reversed(Advertiser), .. llData];
        var hex = "D6BE898E" + "E5" + payload.Length.ToString("X2") + Convert.ToHexString(payload) + "ABCDEF";
        Ble(_clockUs, 37, -48, 0x01, 0, hex);
        _clockUs += 1500;
        Info($"I conn new aa={_o.AccessAddress} crcinit=123456 int={_o.Interval} lat=0 to=200 map=FFFFFFFF1F hop=7 chsel=2 sca=5 t={Device(_clockUs)}", _clockUs);
        _clockUs += 3750; // first anchor after the transmit window delay and the (empty) window
    }

    // Complete service, characteristic and descriptor discovery as a central performs it.
    private void Discovery()
    {
        Att(0, [0x10, 0x01, 0x00, 0xFF, 0xFF, 0x00, 0x28]);
        Att(1, [0x11, 0x06, 0x01, 0x00, 0x05, 0x00, 0x00, 0x18, 0x06, 0x00, 0x09, 0x00, 0x01, 0x18, 0x0A, 0x00, 0x13, 0x00, 0x3A, 0xAE]);
        Att(0, [0x08, 0x01, 0x00, 0x05, 0x00, 0x03, 0x28]);
        Att(1, [0x09, 0x07, 0x02, 0x00, 0x02, 0x03, 0x00, 0x00, 0x2A, 0x04, 0x00, 0x02, 0x05, 0x00, 0x01, 0x2A]);
        Att(0, [0x08, 0x06, 0x00, 0x09, 0x00, 0x03, 0x28]);
        Att(1, [0x09, 0x07, 0x07, 0x00, 0x20, 0x08, 0x00, 0x05, 0x2A]);
        Att(0, [0x08, 0x0A, 0x00, 0x13, 0x00, 0x03, 0x28]);
        Att(1, [0x09, 0x07, 0x0B, 0x00, 0x0C, 0x0C, 0x00, 0x3B, 0xAE, 0x0D, 0x00, 0x10, 0x0E, 0x00, 0x3C, 0xAE,
            0x10, 0x00, 0x02, 0x11, 0x00, 0x3D, 0xAE, 0x12, 0x00, 0x02, 0x13, 0x00, 0x3E, 0xAE]); // 34 byte SDU: two fragments
        Att(0, [0x04, 0x09, 0x00, 0x09, 0x00]);
        Att(1, [0x05, 0x01, 0x09, 0x00, 0x02, 0x29]);
        Att(0, [0x04, 0x0F, 0x00, 0x0F, 0x00]);
        Att(1, [0x05, 0x01, 0x0F, 0x00, 0x02, 0x29]);
    }

    // A hub session like the documented ASCII hub protocol: requests of the controller on the write characteristic (messages
    // longer than 20 characters split over several writes) and the answers on the notify characteristic.
    private void VendorTraffic()
    {
        Message("T041AABBW", "T01711W"); // handshake
        Message("T00EW", "T067E410012W"); // version
        Message("T14407FFF000000000000000W", null); // speed of four ports, 25 characters: two writes
        Message("T00CW", "T027C02W"); // motor status
        Message("T303CFFF00024414800000000000800000000000800000000000W", "T027300W"); // position of port A, 53 characters: three writes
        if (_o.Losses)
        {
            Sdu(1, [0x1B, 0x0E, 0x00, .. Encoding.ASCII.GetBytes("T027408W")], 4);
            Event(true); // the master misses the slave's packet, so the slave sends it again
            Flush();
            _event += 3; // three connection events without any captured packet
            _clockUs += 3L * _o.Interval * 1250;
            Message("T14400000000000000000000W", null); // the first chunk follows the gap: the message started in a doubtful value
        }
    }

    // Writes a message in chunks of 20 characters (Write Command, no response) and notifies the answer, if there is one.
    private void Message(string request, string? answer)
    {
        var bytes = Encoding.ASCII.GetBytes(request);
        for (var i = 0; i < bytes.Length; i += 20)
        {
            Att(0, [0x52, 0x0C, 0x00, .. bytes[i..Math.Min(bytes.Length, i + 20)]]);
        }

        if (answer is not null)
        {
            Att(1, [0x1B, 0x0E, 0x00, .. Encoding.ASCII.GetBytes(answer)]);
        }
    }

    private void Pairing()
    {
        Smp(0, [0x01, 0x03, 0x00, 0x09, 0x10, 0x07, 0x07]); // Pairing Request
        Smp(1, [0x02, 0x03, 0x00, 0x09, 0x10, 0x07, 0x07]);
        Smp(0, [0x03, .. Noise(16)]); // Pairing Confirm
        Smp(1, [0x03, .. Noise(16)]);
        Smp(0, [0x04, .. Noise(16)]); // Pairing Random
        Smp(1, [0x04, .. Noise(16)]);
        Control(0, [0x03, .. Noise(8), .. Noise(2), .. Noise(8), .. Noise(4)]); // LL_ENC_REQ
        Control(1, [0x04, .. Noise(8), .. Noise(4)]); // LL_ENC_RSP
        Control(1, [0x05]); // LL_START_ENC_REQ
        Flush();
        _encrypted = true; // from here on every non-empty PDU is encrypted (a 4 byte MIC is added)
        Control(0, [0x06]); // LL_START_ENC_RSP, encrypted from now on
        Control(1, [0x06]);
        Flush();
        Att(0, [0x52, 0x0C, 0x00, .. Encoding.ASCII.GetBytes("T14400000000000000000000W")]); // what the capture shows is ciphertext
        Att(1, [0x1B, 0x0E, 0x00, .. Encoding.ASCII.GetBytes("T027408W")]);
    }

    // ------------------------------------------------------------------ building blocks

    // Sends an ATT PDU (cid 4) from master (0) or slave (1) and lets the events run until it is delivered.
    private void Att(int dir, byte[] pdu)
    {
        Sdu(dir, pdu, 4);
        Flush();
    }

    // Sends a Security Manager command (cid 6).
    private void Smp(int dir, byte[] command)
    {
        Sdu(dir, command, 6);
        Flush();
    }

    // Queues an L2CAP SDU; it is split into LL fragments.
    private void Sdu(int dir, byte[] pdu, int cid)
    {
        byte[] sdu = [.. BitConverter.GetBytes((ushort)pdu.Length), .. BitConverter.GetBytes((ushort)cid), .. pdu];
        for (var i = 0; i < sdu.Length; i += MaxFragment)
        {
            _queues[dir].Add((i == 0 ? 2 : 1, sdu[i..Math.Min(sdu.Length, i + MaxFragment)]));
        }
    }

    private void Control(int dir, byte[] payload) => _queues[dir].Add((3, payload));

    // Runs connection events until both queues are empty.
    private void Flush()
    {
        while (_queues[0].Count > 0 || _queues[1].Count > 0)
        {
            Event(false);
        }
    }

    // One connection event: the master sends its next PDU (or an empty one), the slave answers. With slaveMissed the
    // master does not acknowledge the slave's packet, so the slave must send it once more in the next event.
    private void Event(bool slaveMissed)
    {
        var channel = _event * 7 % 37;
        var (mLlid, mPayload) = Next(0, false);
        var (sLlid, sPayload) = Next(1, slaveMissed);
        var more0 = _queues[0].Count > 0;
        var more1 = _queues[1].Count > 0;
        Ble(_clockUs, channel, -55, 0x25, _event, DataHex(mLlid, _nesn[0], _sn[0], more0, mPayload));
        Ble(_clockUs + 400, channel, -50, 0x07, _event, DataHex(sLlid, _nesn[1] ^ 1, _sn[1], more1, sPayload));
        if (slaveMissed)
        {
            _sn[0] ^= 1; // the slave got the master's packet ...
            _nesn[1] ^= 1; // ... and acknowledges it; the master's acknowledgement of the slave's packet is missing
        }
        else
        {
            for (var i = 0; i < 2; i++)
            {
                _sn[i] ^= 1;
                _nesn[i] ^= 1;
            }
        }

        _event++;
        _clockUs += _o.Interval * 1250L;
    }

    // The next PDU of a side (an empty one if it has nothing to send); with keep it stays queued for a repetition.
    private (int Llid, byte[] Payload) Next(int dir, bool keep)
    {
        if (_queues[dir].Count == 0)
        {
            return (1, []);
        }

        var pdu = _queues[dir][0];
        if (!keep)
        {
            _queues[dir].RemoveAt(0);
        }

        return pdu;
    }

    // LL packet as the firmware prints it: access address (little endian) + header + payload + CRC.
    private string DataHex(int llid, int nesn, int sn, bool md, byte[] payload)
    {
        var encrypt = _encrypted && payload.Length > 0; // empty PDUs stay plain; others carry a 4 byte MIC
        var body = encrypt ? [.. payload.Select(b => (byte)(b ^ Noise(1)[0])), .. Noise(4)] : payload;
        var length = body.Length;
        var header = llid | (nesn << 2) | (sn << 3) | (md ? 0x10 : 0);
        return Convert.ToHexString(BitConverter.GetBytes(_aa)) + header.ToString("X2") + length.ToString("X2") + Convert.ToHexString(body) + "ABCDEF";
    }

    private byte[] Noise(int count)
    {
        var bytes = new byte[count];
        for (var i = 0; i < count; i++)
        {
            _noise = (_noise * 1103515245 + 12345) & 0x7FFFFFFF;
            bytes[i] = (byte)(_noise >> 16);
        }

        return bytes;
    }

    private void Ble(long atUs, int channel, int rssi, int flags, int evt, string hex) =>
        _lines.Add(new ScenarioLine(atUs, $"B {Device(atUs)} {channel} {rssi} 1 {flags:X2} {evt & 0xFFFF} {hex}"));

    private void Info(string line, long atUs) => _lines.Add(new ScenarioLine(atUs, line));

    // Device time of a relative time (the firmware's 32 bit microsecond counter).
    private long Device(long atUs) => (_baseUs + atUs) & 0xFFFFFFFFL;

    private static byte[] Reversed(string displayHex) => Convert.FromHexString(displayHex).Reverse().ToArray();
}
