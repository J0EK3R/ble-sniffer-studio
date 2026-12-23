// Tests of the dongle link, the line splitter and the port selection (ported from the Python test suite).

using System.Text.Json.Nodes;
using BleSnifferStudio.Link;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Link behaviour against the simulated dongle.
/// </summary>
public sealed class DongleLinkTests : IAsyncDisposable
{
    private readonly List<DongleLink> _links = [];

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var link in _links)
        {
            await link.CloseAsync();
        }
    }

    private (DongleLink Link, List<string> States, List<string> Lines, List<int> Connects) Make(SimulatedDongle dongle, bool start = true)
    {
        var states = new List<string>();
        var lines = new List<string>();
        var connects = new List<int>();
        var link = new DongleLink(dongle, () => "SIM0", (line, _) => { lock (lines) { lines.Add(line); } }, SystemClock.Instance,
            new DongleLinkOptions { RetryInitial = TimeSpan.FromMilliseconds(30), RetryMax = TimeSpan.FromMilliseconds(100) });
        link.StateChanged += s => { lock (states) { states.Add(s); } };
        link.OnConnect = () => { connects.Add(1); return Task.CompletedTask; };
        _links.Add(link);
        if (start)
        {
            link.Start();
        }

        return (link, states, lines, connects);
    }

    private static Task<bool> Connected(DongleLink link) => Polling.UntilAsync(() => link.State == LinkStates.Connected);

    /// <summary>
    /// The handshake sends stop and info and learns the firmware version.
    /// </summary>
    [Fact]
    public async Task HandshakeReadsFirmwareInfo()
    {
        var dongle = new SimulatedDongle();
        var (link, states, _, connects) = Make(dongle);
        Assert.True(await Connected(link));
        Assert.Equal(["stop", "info"], dongle.Sent.Take(2));
        Assert.Equal("2.1.0", link.FwVersion);
        Assert.True(link.FwOk);
        Assert.Equal("SIM0", link.Port);
        Assert.Equal([LinkStates.Connected], states);
        Assert.Single(connects);
    }

    /// <summary>
    /// Firmware older than 2.1.0 is flagged.
    /// </summary>
    [Fact]
    public async Task OldFirmwareIsNotOk()
    {
        var (link, _, _, _) = Make(new SimulatedDongle("2.0.0"));
        Assert.True(await Connected(link));
        Assert.False(link.FwOk);
    }

    /// <summary>
    /// OK completes a command, E fails it, data lines go to the line callback.
    /// </summary>
    [Fact]
    public async Task CommandsAnswersAndDataLinesAreSeparated()
    {
        var dongle = new SimulatedDongle();
        var (link, _, lines, _) = Make(dongle);
        Assert.True(await Connected(link));
        dongle.Emit("B 1 2 3");
        await link.CommandAsync("mode ble");
        var ex = await Assert.ThrowsAsync<DongleException>(() => link.CommandAsync("frobnicate"));
        Assert.Contains("unknown command", ex.Message);
        Assert.True(await Polling.UntilAsync(() => { lock (lines) { return lines.Contains("B 1 2 3"); } }));
    }

    /// <summary>
    /// A silent dongle makes the command time out with the documented message.
    /// </summary>
    [Fact]
    public async Task CommandTimesOut()
    {
        var dongle = new SimulatedDongle();
        var (link, _, _, _) = Make(dongle);
        Assert.True(await Connected(link));
        dongle.Silent = true;
        var ex = await Assert.ThrowsAsync<DongleTimeoutException>(() => link.CommandAsync("start", TimeSpan.FromMilliseconds(150)));
        Assert.Equal("no answer from dongle for 'start'", ex.Message);
    }

    /// <summary>
    /// Without a connection commands fail with LinkDownException.
    /// </summary>
    [Fact]
    public async Task CommandWithoutConnectionFails()
    {
        var (link, _, _, _) = Make(new SimulatedDongle(), start: false);
        await Assert.ThrowsAsync<LinkDownException>(() => link.CommandAsync("stop"));
    }

    /// <summary>
    /// Unplug and replug: the link reconnects and counts the reconnect.
    /// </summary>
    [Fact]
    public async Task UnplugAndReplugReconnects()
    {
        var dongle = new SimulatedDongle();
        var (link, states, _, connects) = Make(dongle);
        Assert.True(await Connected(link));
        dongle.Unplug();
        Assert.True(await Polling.UntilAsync(() => link.State == LinkStates.Disconnected));
        Assert.False(string.IsNullOrEmpty(link.LastError));
        dongle.Replug();
        Assert.True(await Connected(link));
        Assert.Equal(1, link.Reconnects);
        Assert.Equal(2, connects.Count);
        lock (states)
        {
            Assert.Equal([LinkStates.Connected, LinkStates.Disconnected, LinkStates.Connected], states);
        }
    }

    /// <summary>
    /// A command that waits for an answer fails when the link dies meanwhile.
    /// </summary>
    [Fact]
    public async Task CommandFailsWhenLinkDiesWhileWaiting()
    {
        var dongle = new SimulatedDongle();
        var (link, _, _, _) = Make(dongle);
        Assert.True(await Connected(link));
        dongle.Silent = true;
        var pending = link.CommandAsync("start", TimeSpan.FromSeconds(5));
        dongle.Unplug();
        await Assert.ThrowsAsync<DongleException>(() => pending);
    }

    /// <summary>
    /// Release gives the port back without reconnecting until re-acquired.
    /// </summary>
    [Fact]
    public async Task ReleaseAndReacquire()
    {
        var dongle = new SimulatedDongle();
        var (link, _, _, _) = Make(dongle);
        Assert.True(await Connected(link));
        var opens = dongle.Opens;
        await link.ReleaseAsync();
        Assert.Equal(LinkStates.Released, link.State);
        Assert.False(await Polling.UntilAsync(() => dongle.Opens > opens, 300));
        link.Reacquire();
        Assert.True(await Connected(link));
        Assert.Equal(opens + 1, dongle.Opens);
    }

    /// <summary>
    /// A dongle that is absent at start connects as soon as it shows up.
    /// </summary>
    [Fact]
    public async Task AbsentDongleConnectsLater()
    {
        var dongle = new SimulatedDongle();
        dongle.Unplug();
        var (link, _, _, _) = Make(dongle);
        Assert.False(await Polling.UntilAsync(() => link.State == LinkStates.Connected, 250));
        dongle.Replug();
        Assert.True(await Connected(link));
    }

    /// <summary>
    /// Closing sends a final stop.
    /// </summary>
    [Fact]
    public async Task CloseSendsStop()
    {
        var dongle = new SimulatedDongle();
        var (link, _, _, _) = Make(dongle);
        Assert.True(await Connected(link));
        await link.CloseAsync();
        Assert.Equal("stop", dongle.Sent[^1]);
    }

    /// <summary>
    /// A failing OnConnect callback does not drop the link.
    /// </summary>
    [Fact]
    public async Task FailingOnConnectKeepsTheLink()
    {
        var dongle = new SimulatedDongle();
        var (link, _, _, _) = Make(dongle, start: false);
        link.OnConnect = () => throw new InvalidOperationException("boom");
        link.Start();
        Assert.True(await Connected(link));
        await Task.Delay(100);
        Assert.Equal(LinkStates.Connected, link.State);
    }
}

/// <summary>
/// Line splitting of the byte stream.
/// </summary>
public class LineSplitterTests
{
    /// <summary>
    /// LF and CRLF, partial lines and empty lines are handled.
    /// </summary>
    [Fact]
    public void SplitsLinesAcrossChunks()
    {
        var s = new LineSplitter();
        Assert.Empty(s.Feed("B 1 2"u8));
        Assert.Equal(["B 1 2 3", "OK"], s.Feed(" 3\r\n\r\nOK\n"u8));
        Assert.Equal(["x"], s.Feed("x\n"u8));
    }

    /// <summary>
    /// An overlong line without newline is dropped and the stream recovers at the next line.
    /// </summary>
    [Fact]
    public void OverlongGarbageIsDropped()
    {
        var s = new LineSplitter();
        Assert.Empty(s.Feed(new byte[LineSplitter.MaxLineBytes + 10].Select(_ => (byte)'a').ToArray()));
        Assert.Equal(["OK"], s.Feed("tail\nOK\n"u8));
    }
}

/// <summary>
/// Port selection rules.
/// </summary>
public class PortSelectionTests
{
    private static readonly PortInfo Sniffer = new("COM7", 0x2FE3, 0x0100, "XN297L Sniffer", "bluetooth-protocols");
    private static readonly PortInfo Other = new("COM3", 0x0403, 0x6001, "USB Serial", "FTDI");
    private static readonly PortInfo Zephyr = new("COM9", 0x2FE3, 0x0100, "Zephyr CDC", "Zephyr");

    /// <summary>
    /// The selection order is configured port, product string, USB id, the only port.
    /// </summary>
    [Fact]
    public void SelectionOrder()
    {
        Assert.Equal("COM3", PortSelection.Select([Sniffer, Other], "COM3", PortSelection.DefaultUsbIds));
        Assert.Equal("COM7", PortSelection.Select([Other, Sniffer], null, PortSelection.DefaultUsbIds));
        Assert.Equal("COM9", PortSelection.Select([Other, Zephyr], null, PortSelection.DefaultUsbIds));
        Assert.Equal("COM3", PortSelection.Select([Other, Zephyr], null, ["0403:6001"]));
        Assert.Equal("COM3", PortSelection.Select([Other], null, PortSelection.DefaultUsbIds));
    }

    /// <summary>
    /// Ambiguous or missing dongles list the candidates.
    /// </summary>
    [Fact]
    public void ErrorsListCandidates()
    {
        Assert.Contains("COM3", Assert.Throws<PortException>(() => PortSelection.Select([Other, new PortInfo("COM4")], null, PortSelection.DefaultUsbIds)).Message);
        Assert.Contains("no serial ports", Assert.Throws<PortException>(() => PortSelection.Select([], null, PortSelection.DefaultUsbIds)).Message);
        Assert.Contains("several", Assert.Throws<PortException>(() =>
            PortSelection.Select([Sniffer, new PortInfo("COM8", Product: "XN297L Sniffer")], null, PortSelection.DefaultUsbIds)).Message);
    }

    /// <summary>
    /// USB id formatting and table output.
    /// </summary>
    [Fact]
    public void DescribeAndUsbId()
    {
        Assert.Equal("2FE3:0100", Sniffer.UsbId);
        Assert.Equal("", new PortInfo("x").UsbId);
        Assert.Contains("COM7", PortSelection.Describe([Sniffer]));
    }
}

/// <summary>
/// The simulated dongle itself (it is part of the product: --simulate and every test rely on it).
/// </summary>
public class SimulatedDongleTests
{
    /// <summary>
    /// The XN297L encoder is the inverse of the decoder and reproduces the frames of the Python reference encoder.
    /// </summary>
    [Fact]
    public void EncodeFrameMatchesReferenceEncoder()
    {
        var vector = Vectors.Load("stream-xn.json");
        var line = vector["events"]!.AsArray().First(e => e!["line"]?.GetValue<string>().StartsWith("P 1000 ") == true)!["line"]!.GetValue<string>();
        var expected = line.Split(' ')[4];
        byte[] addr = [0xC1, 0xC2, 0xC3, 0xC4, 0xC5];
        byte[] payload = [0xAD, 0x12, 0x34, 0x80, 0x80, 0x80, 0x4F, 0x52];
        Assert.Equal(expected, Convert.ToHexString(Protocol.Xn297l.EncodeFrame(addr, payload, true, true)));
        var decoded = Protocol.Xn297l.DecodeFrame(Protocol.Xn297l.EncodeFrame(addr, payload, true, false), 5, 0, true);
        Assert.NotNull(decoded);
        Assert.True(decoded.CrcOk);
        Assert.Equal(payload, decoded.Payload);
    }

    /// <summary>
    /// The traffic generator emits frames only while the dongle is running and the engine decodes them.
    /// </summary>
    [Fact]
    public async Task TrafficGeneratorFeedsTheEngine()
    {
        await using var rig = await EngineRig.CreateAsync();
        await using var traffic = new SimulatedTraffic(rig.Dongle, TimeSpan.FromMilliseconds(10));
        traffic.Start();
        await Task.Delay(100);
        Assert.Equal(0, rig.Engine.LastSeq); // not started yet: silent
        await rig.Engine.StartAsync();
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 6));
        var devices = rig.Engine.ListDevices("ble", null, null, "last_seen", 30);
        Assert.Contains(devices["devices"]!.AsArray(), d => d!["name"]?.GetValue<string>() == "Sim Beacon");
        await rig.Engine.ConfigureAsync(JsonNode.Parse("""{"mode":"xn297l"}""")!.AsObject(), true);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.ListDevices("xn", null, null, "last_seen", 30)["total"]!.Num() > 0));
    }
}
