// Test helper (shared by the test projects): feeds firmware lines through the decoder and the link analyzer like the engine does, without threads.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;
using Microsoft.Extensions.Logging.Abstractions;

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// Decoder + analyzer + a pipeline in strict mode; frames get sequence numbers like in the ring buffer.
/// </summary>
public sealed class AnalyzerRig
{
    private readonly Decoder _decoder = new();
    private long _seq;
    private long _t = 1000;
    private long _rxUs = 1_700_000_000_000_000;

    /// <summary>
    /// The service under test (strict builders: a violated range invariant throws).
    /// </summary>
    public DissectionService Service { get; }

    /// <summary>
    /// The frames fed so far.
    /// </summary>
    public List<Frame> Frames { get; } = [];

    /// <summary>
    /// Creates the rig; <paramref name="modules"/> are extra dissector modules (for example the vendor protocols).
    /// </summary>
    public AnalyzerRig(IEnumerable<IDissectorModule>? modules = null) =>
        Service = new DissectionService(seq => Frames.FirstOrDefault(f => f.Seq == seq), new TestClock(), NullLogger.Instance, modules, true);

    /// <summary>
    /// Sets the decode context (XN297L tests: address length, scrambler, promiscuous capture).
    /// </summary>
    public void SetContext(DecodeContext context) => _decoder.SetContext(context);

    /// <summary>
    /// Link analyzer of the service.
    /// </summary>
    public LinkAnalyzer Analyzer => Service.Analyzer;

    /// <summary>
    /// Feeds a firmware line; returns the first resulting frame (null if the line yields none).
    /// </summary>
    public Frame? Feed(string line)
    {
        _rxUs += 1000;
        var frames = _decoder.DecodeLine(line, _rxUs) ?? throw new InvalidOperationException("line not recognised: " + line);
        foreach (var frame in frames)
        {
            Analyzer.Analyze(frame);
            frame.Seq = ++_seq;
            Frames.Add(frame);
        }

        return frames.Count > 0 ? frames[0] : null;
    }

    /// <summary>
    /// Feeds a CONNECT_IND frame and the "conn new" event of a connection.
    /// </summary>
    public void Connect(string aa = "50655A21", string advertiser = "C0DE00000001", int interval = 24)
    {
        ConnectInd(aa, advertiser, interval);
        Feed($"I conn new aa={aa} crcinit=123456 int={interval} lat=0 to=200 map=FFFFFFFF1F hop=7 chsel=2 sca=5 t={_t += 1500}");
    }

    /// <summary>
    /// Feeds only a CONNECT_IND frame (a connection the dongle does not follow, or the frame before "I conn new").
    /// <paramref name="header"/> is the advertising PDU header (0xE5: ChSel 2, both addresses random; 0x25: public).
    /// </summary>
    public void ConnectInd(string aa = "50655A21", string advertiser = "C0DE00000001", int interval = 24, byte header = 0xE5)
    {
        var llData = Convert.FromHexString(AccessAddressWire(aa)).Concat(new byte[] { 0x56, 0x34, 0x12, 3, 0, 0 })
            .Concat(BitConverter.GetBytes((ushort)interval)).Concat(new byte[] { 0, 0, 200, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0x1F, 0xA7 }).ToArray();
        byte[] payload = [.. Reverse("F00D00000002"), .. Reverse(advertiser), .. llData];
        Feed($"B {_t += 1000} 37 -50 1 01 0 " + Lines.AdvHex(header, payload));
    }

    /// <summary>
    /// Feeds one data packet. <paramref name="llid"/>, <paramref name="sn"/>, <paramref name="nesn"/> are the header bits.
    /// </summary>
    public Frame Data(string dir, int llid, int sn, int nesn, byte[] payload, int evt = 0, string aa = "50655A21", int extraFlags = 0, bool crcOk = true)
    {
        var header = llid | (nesn << 2) | (sn << 3);
        var flags = 0x04 | (dir == "S->M" ? 0x02 : 0) | (crcOk ? 0x01 : 0) | extraFlags;
        return Feed($"B {_t += 30000} 12 -60 1 {flags:X2} {evt} {Lines.DataHex(aa, (byte)header, payload)}")!;
    }

    /// <summary>
    /// Sends an SDU as LL packets of at most <paramref name="fragment"/> bytes; SN alternates per direction through <paramref name="sn"/>.
    /// </summary>
    public List<Frame> Sdu(string dir, int[] sn, int cid, byte[] pdu, int fragment = 27, int evt = 0, string aa = "50655A21")
    {
        byte[] sdu = [.. BitConverter.GetBytes((ushort)pdu.Length), .. BitConverter.GetBytes((ushort)cid), .. pdu];
        var frames = new List<Frame>();
        var d = dir == "M->S" ? 0 : 1;
        for (var i = 0; i < sdu.Length; i += fragment)
        {
            frames.Add(Data(dir, i == 0 ? 2 : 1, sn[d], 0, sdu[i..Math.Min(sdu.Length, i + fragment)], evt++, aa));
            sn[d] ^= 1;
        }

        return frames;
    }

    /// <summary>
    /// ATT PDU as one SDU.
    /// </summary>
    public Frame Att(string dir, int[] sn, byte[] pdu, int evt = 0, string aa = "50655A21") => Sdu(dir, sn, 4, pdu, 27, evt, aa)[^1];

    private static string AccessAddressWire(string aa) => Convert.ToHexString(Convert.FromHexString(aa).Reverse().ToArray());

    private static byte[] Reverse(string hex) => Convert.FromHexString(hex).Reverse().ToArray();
}

/// <summary>
/// Clock that only moves when told to.
/// </summary>
public sealed class TestClock : IClock
{
    private long _us = 1_000_000;

    public long NowUs() => _us;

    public void Advance(long us) => _us += us;
}
