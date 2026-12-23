// Tests of the building blocks of the multi dongle mode: clock alignment, duplicate detection, port selection, settings.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Link;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class ClockAlignerTests
{
    /// <summary>
    /// Two hours of traffic from a dongle whose clock runs 80 ppm fast with 0..8 ms of arrival jitter: after the first seconds the mapped
    /// time stays within 5 ms of the true time and never runs backwards.
    /// </summary>
    [Theory]
    [InlineData(80.0)]
    [InlineData(-80.0)]
    public void StaysWithinFiveMillisecondsAndMonotonic(double ppm)
    {
        var aligner = new ClockAligner();
        var random = new Random(7);
        long previous = long.MinValue;
        long worst = 0;
        const long offset = 123_456_789; // true host time minus device time at the start
        for (long trueUs = 1_000_000; trueUs < 7_200_000_000; trueUs += 250_000) // four packets per second
        {
            var dev = (long)(trueUs * (1 + ppm / 1e6));
            var rx = trueUs + offset + random.Next(0, 8001);
            var ts = aligner.Map(dev, rx);
            Assert.True(ts >= previous);
            previous = ts;
            if (trueUs > 30_000_000)
            {
                worst = Math.Max(worst, Math.Abs(ts - (trueUs + offset)));
            }
        }

        Assert.True(worst < 5_000, $"worst error {worst} us");
    }

    /// <summary>
    /// A device clock that restarts is noticed as a jump and the aligner starts over.
    /// </summary>
    [Fact]
    public void ADeviceClockJumpIsDetected()
    {
        var aligner = new ClockAligner();
        aligner.Map(1_000_000, 11_000_000);
        Assert.False(aligner.Jumped(2_000_000, 12_000_000, 2_000_000));
        Assert.True(aligner.Jumped(100, 15_000_000, 2_000_000));
        aligner.Reset();
        Assert.Equal(12_000_000, aligner.Map(100, 12_000_000));
    }
}

public sealed class FrameDeduperTests
{
    private static Frame Ble(byte b, int channel = 37) => new() { Kind = FrameKinds.Ble, Data = [b, 1, 2], Channel = channel, CrcOk = true };

    /// <summary>
    /// Same bytes from another dongle inside the window = duplicate; outside, same dongle, other channel or other bytes = not.
    /// </summary>
    [Fact]
    public void WindowDongleAndKeyRules()
    {
        var deduper = new FrameDeduper(5);
        Assert.False(deduper.IsDuplicate("a", Ble(1), 1_000_000));
        Assert.True(deduper.IsDuplicate("b", Ble(1), 1_004_000));
        Assert.False(deduper.IsDuplicate("b", Ble(1), 1_020_000)); // too late: a new packet, becomes the reference
        Assert.False(deduper.IsDuplicate("b", Ble(1), 1_021_000)); // the same dongle never matches itself
        Assert.False(deduper.IsDuplicate("a", Ble(2), 1_021_000)); // other bytes
        Assert.False(deduper.IsDuplicate("a", Ble(1, 38), 1_021_000)); // other channel
    }

    /// <summary>
    /// Only good BLE packets and XN297L packets can be duplicates; events, markers and bad CRCs cannot.
    /// </summary>
    [Fact]
    public void OnlyPacketsApply()
    {
        Assert.True(FrameDeduper.Applies(Ble(1)));
        Assert.True(FrameDeduper.Applies(new Frame { Kind = FrameKinds.Xn }));
        Assert.False(FrameDeduper.Applies(new Frame { Kind = FrameKinds.Ble, CrcOk = false }));
        Assert.False(FrameDeduper.Applies(new Frame { Kind = FrameKinds.Conn }));
        Assert.False(FrameDeduper.Applies(new Frame { Kind = FrameKinds.Mark }));
    }

    /// <summary>
    /// The table is bounded: an old key is forgotten after many others.
    /// </summary>
    [Fact]
    public void TheTableIsBounded()
    {
        var deduper = new FrameDeduper(5);
        deduper.IsDuplicate("a", Ble(1), 0);
        for (var i = 0; i < 3000; i++)
        {
            deduper.IsDuplicate("a", new Frame { Kind = FrameKinds.Ble, Data = [9, (byte)i, (byte)(i >> 8)], Channel = 37, CrcOk = true }, 0);
        }

        Assert.False(deduper.IsDuplicate("b", Ble(1), 1_000)); // forgotten
    }
}

public sealed class PortSelectionForTests
{
    private static readonly PortInfo A = new("COM3", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-A");
    private static readonly PortInfo B = new("COM4", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-B");
    private static readonly PortInfo C = new("COM5", 0x2FE3, 0x0100, "XN297L Sniffer", "", "SER-C");

    private static string Pick(PortInfo[] ports, PortSelection.Pin own, string id, PortSelection.Pin[] others, PortClaims? claims = null) =>
        PortSelection.SelectFor(ports, own, PortSelection.DefaultUsbIds, id, others, claims ?? new PortClaims());

    /// <summary>
    /// A typed port is used as it is; a serial finds the port that reports it, wherever it is today.
    /// </summary>
    [Fact]
    public void PortAndSerial()
    {
        Assert.Equal("COM9", Pick([A, B], new(Port: "COM9", Serial: null), "d1", []));
        Assert.Equal("COM4", Pick([A, B], new(null, "SER-B"), "d1", []));
        Assert.Equal("COM4", Pick([A, B], new(null, "ser-b"), "d1", [])); // serial numbers compare without case
        var ex = Assert.Throws<PortException>(() => Pick([A, B], new(null, "SER-X"), "d1", []));
        Assert.Contains("no dongle with serial SER-X", ex.Message);
        Assert.Contains("COM3", ex.Message);
    }

    /// <summary>
    /// An automatic entry takes the dongle nobody else names or owns.
    /// </summary>
    [Fact]
    public void AutomaticEntryLeavesNamedAndClaimedPortsAlone()
    {
        var claims = new PortClaims();
        Assert.Equal("COM5", Pick([A, B, C], new(null, null), "auto", [new(null, "SER-A"), new("COM4", null)], claims));
        claims.Claim("other", "COM5");
        Assert.Throws<PortException>(() => Pick([A, B, C], new(null, null), "auto", [new(null, "SER-A"), new("COM4", null)], claims)); // nothing left
        claims.Release("other");
        Assert.Equal("COM5", Pick([A, B, C], new(null, null), "auto", [new(null, "SER-A"), new("COM4", null)], claims));
    }

    /// <summary>
    /// Two dongles can never end up on one port.
    /// </summary>
    [Fact]
    public void ClaimsStopTwoDonglesOnOnePort()
    {
        var claims = new PortClaims();
        Assert.Equal("COM3", Pick([A, B], new("COM3", null), "d1", [], claims));
        var ex = Assert.Throws<PortException>(() => Pick([A, B], new("COM3", null), "d2", [], claims));
        Assert.Contains("already used by dongle 'd1'", ex.Message);
        Assert.Equal("COM3", Pick([A, B], new("COM3", null), "d1", [], claims)); // the owner may select again (reconnect)
    }

    /// <summary>
    /// A selection that fails leaves no claim behind, and a claim is made only when nobody else owns the port.
    /// </summary>
    [Fact]
    public void AFailingSelectionDropsTheOldClaimAndTryClaimIsExclusive()
    {
        var claims = new PortClaims();
        Assert.Equal("COM3", Pick([A, B], new("COM3", null), "d1", [], claims));
        Assert.Throws<PortException>(() => Pick([A, B], new(null, "NO-SUCH"), "d1", [], claims));
        Assert.Null(claims.OwnerOf("COM3"));
        Assert.True(claims.TryClaim("d2", "COM3", out _));
        Assert.False(claims.TryClaim("d1", "com3", out var owner));
        Assert.Equal("d2", owner);
    }

    /// <summary>
    /// Two ports reporting the same serial are an error that says so.
    /// </summary>
    [Fact]
    public void EqualSerialsAreReported()
    {
        var twin = A with { Device = "COM8" };
        Assert.Contains("several ports report the serial", Assert.Throws<PortException>(() => Pick([A, twin], new(null, "SER-A"), "d1", [])).Message);
    }

    /// <summary>
    /// The legacy selection (no entries) keeps its texts.
    /// </summary>
    [Fact]
    public void LegacySelectIsUntouched()
    {
        Assert.Contains("sniffer dongle not found; set 'port' in the config or use --port", Assert.Throws<PortException>(() =>
            PortSelection.Select([new PortInfo("COM1"), new PortInfo("COM2")], null, PortSelection.DefaultUsbIds)).Message);
    }
}

public sealed class DongleSettingsTests : IDisposable
{
    private static readonly Dictionary<string, string> Env = new() { ["BLE_SNIFFER_MCP_TOKEN"] = "tok" };
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-dongle-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    private Settings Load(string toml)
    {
        var path = Path.Combine(_dir, "cfg.toml");
        File.WriteAllText(path, toml);
        return SettingsLoader.Load(path, Env);
    }

    private string Error(string toml) => Assert.Throws<ConfigFileException>(() => Load(toml)).Message;

    /// <summary>
    /// A file without dongle entries describes the classic single dongle; the new keys have their defaults.
    /// </summary>
    [Fact]
    public void LegacyFileHasNoEntries()
    {
        var settings = Load("[sniffer]\nport = \"COM4\"\n");
        Assert.Empty(settings.Sniffer.Dongles);
        Assert.False(settings.Sniffer.IsMulti());
        Assert.Equal(5, settings.Sniffer.DedupeWindowMs);
        var specs = DongleSpecBuilder.Build(settings, new Simulation.SimulatedDongle(), new Simulation.SimulatedDongleSet(1).Ports, new PortClaims());
        Assert.Equal("d1", Assert.Single(specs).Id);
    }

    /// <summary>
    /// Entries are read with all their keys; the dongle's initial keys win over the shared ones.
    /// </summary>
    [Fact]
    public void EntriesAreRead()
    {
        var settings = Load("""
            [sniffer]
            autostart = false
            [sniffer.initial]
            mode = "ble"
            dwell_ms = 100
            [[sniffer.dongle]]
            id = "ch37"
            label = "Channel 37"
            serial = "E7A2C3F10B5D9A44"
            [sniffer.dongle.initial]
            adv_channels = "37"
            dwell_ms = 0
            [[sniffer.dongle]]
            id = "ch38"
            port = "COM9"
            enabled = false
            autostart = true
            """);
        Assert.Equal(["ch37", "ch38"], settings.Sniffer.Dongles.Select(d => d.Id));
        Assert.True(settings.Sniffer.IsMulti());
        var specs = DongleSpecBuilder.Build(settings, new Simulation.SimulatedDongle(), new Simulation.SimulatedDongleSet(1).Ports, new PortClaims());
        Assert.Equal(("37", 0L, "ble"), (specs[0].Initial["adv_channels"]!.GetValue<string>(), (long)specs[0].Initial["dwell_ms"]!.AsValue().GetValue<long>(), specs[0].Initial["mode"]!.GetValue<string>()));
        Assert.False(specs[0].Autostart); // the shared default
        Assert.True(specs[1].Autostart);
        Assert.False(specs[1].Enabled);
    }

    /// <summary>
    /// Every validation rule gives its own message.
    /// </summary>
    [Fact]
    public void ValidationRules()
    {
        const string two = "[[sniffer.dongle]]\nid = \"a\"\nport = \"COM1\"\n[[sniffer.dongle]]\nid = \"b\"\nport = \"COM2\"\n";
        Assert.Contains("id 'Bad Id'", Error("[[sniffer.dongle]]\nid = \"Bad Id\"\n"));
        Assert.Contains("either 'port' or 'serial'", Error("[[sniffer.dongle]]\nid = \"a\"\nport = \"COM1\"\nserial = \"X\"\n"));
        Assert.Contains("id 'a' is used twice", Error(two.Replace("\"b\"", "\"a\"")));
        Assert.Contains("port 'COM1' is used twice", Error(two.Replace("COM2", "COM1")));
        Assert.Contains("serial 'S' is used twice", Error("[[sniffer.dongle]]\nid = \"a\"\nserial = \"S\"\n[[sniffer.dongle]]\nid = \"b\"\nserial = \"S\"\n"));
        Assert.Contains("at most one entry may have neither", Error("[[sniffer.dongle]]\nid = \"a\"\n[[sniffer.dongle]]\nid = \"b\"\n"));
        Assert.Contains("cannot be combined with several", Error("[sniffer]\nport = \"COM7\"\n" + two));
        Assert.Contains("at most 8", Error(string.Concat(Enumerable.Range(1, 9).Select(i => $"[[sniffer.dongle]]\nid = \"d{i}\"\nport = \"COM{i}\"\n"))));
        Assert.Contains("at least one dongle must be enabled", Error(two.Replace("port = \"COM1\"", "port = \"COM1\"\nenabled = false").Replace("port = \"COM2\"", "port = \"COM2\"\nenabled = false")));
        Assert.Contains("unknown key 'colour'", Error("[[sniffer.dongle]]\nid = \"a\"\ncolour = \"red\"\n"));
        Assert.Contains("expected str", Error("[[sniffer.dongle]]\nid = 5\n"));
        Assert.Contains("dedupe_window_ms must be 0..50", Error("[sniffer]\ndedupe_window_ms = 51\n"));
        Assert.Contains("initial", Error("[[sniffer.dongle]]\nid = \"a\"\n[sniffer.dongle.initial]\nmode = \"warp\"\n"));
        _ = Load(two); // the valid file loads
    }

    /// <summary>
    /// The command line port is refused together with several entries (exit code 2 in the CLI).
    /// </summary>
    [Fact]
    public void CommandLinePortCannotBeCombined()
    {
        var path = Path.Combine(_dir, "cfg.toml");
        File.WriteAllText(path, "[[sniffer.dongle]]\nid = \"a\"\nport = \"COM1\"\n[[sniffer.dongle]]\nid = \"b\"\nport = \"COM2\"\n");
        Assert.Contains("--port", Assert.Throws<ConfigFileException>(() => SettingsLoader.Load(path, Env, s => s.Sniffer.Port = "COM7")).Message);
    }

    /// <summary>
    /// Entries survive a round trip through the config file writer (arrays of tables, sub tables, backup).
    /// </summary>
    [Fact]
    public void EntriesRoundTripThroughTheWriter()
    {
        var path = Path.Combine(_dir, "out.toml");
        var entries = new JsonArray(
            new JsonObject { ["id"] = "a", ["label"] = "First \"one\"", ["serial"] = "S1", ["initial"] = new JsonObject { ["adv_channels"] = "37", ["dwell_ms"] = 0 } },
            new JsonObject { ["id"] = "b", ["port"] = "COM2", ["enabled"] = false });
        ConfigFileWriter.SaveSections(path, new JsonObject { ["sniffer"] = new JsonObject { ["dongle"] = entries, ["dedupe_window_ms"] = 3 } });
        ConfigFileWriter.SaveSections(path, new JsonObject { ["sniffer"] = new JsonObject { ["buffer_frames"] = 500 } }); // a second save keeps them and writes a .bak
        Assert.True(File.Exists(path + ".bak"));
        var settings = SettingsLoader.Load(path, Env);
        Assert.Equal(["a", "b"], settings.Sniffer.Dongles.Select(d => d.Id));
        Assert.Equal("First \"one\"", settings.Sniffer.Dongles[0].Label);
        Assert.Equal("37", settings.Sniffer.Dongles[0].Initial["adv_channels"]!.GetValue<string>());
        Assert.False(settings.Sniffer.Dongles[1].Enabled);
        Assert.Equal((3, 500), (settings.Sniffer.DedupeWindowMs, settings.Sniffer.BufferFrames));
        // an entry list removed again
        ConfigFileWriter.SaveSections(path, new JsonObject { ["sniffer"] = new JsonObject { ["dongle"] = null } });
        Assert.Empty(SettingsLoader.Load(path, Env).Sniffer.Dongles);
    }
}
