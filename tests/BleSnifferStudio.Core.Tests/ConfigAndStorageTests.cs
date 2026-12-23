// Tests of SnifferConfig (vectors), the ring buffer and the device registry LRU (vectors).

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;
using BleSnifferStudio.Storage;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Configuration merge, effective view, firmware commands and decode context.
/// </summary>
public class SnifferConfigTests
{
    /// <summary>
    /// Every update of the vector set behaves like the Python implementation (result or error text).
    /// </summary>
    [Fact]
    public void MergeMatchesPython()
    {
        foreach (var c in Vectors.Load("config.json").AsArray())
        {
            var updates = c!["updates"]!.AsObject();
            if (c["error"] is { } error)
            {
                var ex = Assert.Throws<ConfigException>(() => new SnifferConfig().Merge(updates));
                Assert.Equal(error.GetValue<string>(), ex.Message);
                continue;
            }

            var config = new SnifferConfig().Merge(updates);
            JsonAssert.Equal(c["effective"], config.Effective(), updates.ToJsonString());
            Assert.Equal(c["commands"]!.AsArray().Select(n => n!.GetValue<string>()), config.BuildCommands());
            var ctx = config.ToDecodeContext(7);
            var e = c["context"]!;
            Assert.Equal(new DecodeContext(e["gen"]!.GetValue<int>(), e["mode"]!.GetValue<string>(), e["addr_len"]!.GetValue<int>(),
                e["payload_len"]!.GetValue<int>(), e["scrambled"]!.GetValue<bool>(), e["promiscuous"]!.GetValue<bool>(),
                e["raw"]!.GetValue<bool>(), e["rate"]!.GetValue<int>()), ctx);
        }
    }

    /// <summary>
    /// A failed merge leaves the original untouched and updates accumulate over several merges.
    /// </summary>
    [Fact]
    public void MergeIsImmutableAndAccumulates()
    {
        var a = new SnifferConfig();
        var b = a.Merge(JsonNode.Parse("""{"dwell_ms": 100}""")!.AsObject());
        var c = b.Merge(JsonNode.Parse("""{"rssi_min": -70}""")!.AsObject());
        Assert.Equal(300, a.DwellMs);
        Assert.Equal((100, -70), (c.DwellMs, c.RssiMin));
        Assert.Throws<ConfigException>(() => c.Merge(JsonNode.Parse("""{"dwell_ms": 5, "rssi_min": 9}""")!.AsObject()));
        Assert.Equal(100, c.DwellMs);
    }

    /// <summary>
    /// Switching the mode keeps the settings of the other mode.
    /// </summary>
    [Fact]
    public void ModeSwitchKeepsOtherModeValues()
    {
        var ble = new SnifferConfig().Merge(JsonNode.Parse("""{"dwell_ms": 123}""")!.AsObject());
        var xn = ble.Merge(JsonNode.Parse("""{"mode": "xn297l", "channels": "5"}""")!.AsObject());
        var back = xn.Merge(JsonNode.Parse("""{"mode": "ble"}""")!.AsObject());
        Assert.Equal((123, "5"), (back.DwellMs, back.Channels));
    }
}

/// <summary>
/// Ring buffer behaviour (vectors from the Python implementation plus edge cases).
/// </summary>
public class FrameBufferTests
{
    private static Frame Mark(int i) => new() { Kind = FrameKinds.Mark, TsUs = i, Label = i.ToString() };

    /// <summary>
    /// Overwrite, gap and clear semantics are identical to Python.
    /// </summary>
    [Fact]
    public void ScenarioMatchesPython()
    {
        var v = Vectors.Load("storage.json")["buffer"]!;
        var buf = new FrameBuffer(100);
        for (var i = 0; i < 130; i++)
        {
            buf.Append(Mark(i));
        }

        var a = v["after130"]!;
        Assert.Equal(a["oldest"]!.GetValue<long>(), buf.OldestSeq);
        Assert.Equal(a["last"]!.GetValue<long>(), buf.LastSeq);
        Assert.Equal(a["len"]!.GetValue<int>(), buf.Count);
        Assert.Equal(a["gap0"]!.GetValue<bool>(), buf.HasGap(0));
        Assert.Equal(a["gap30"]!.GetValue<bool>(), buf.HasGap(30));
        Assert.Equal(a["gap29"]!.GetValue<bool>(), buf.HasGap(29));
        Assert.Equal(a["since125"]!.AsArray().Select(n => n!.GetValue<long>()), buf.Since(125).Select(f => f.Seq));
        Assert.Equal(a["since0_first"]!.GetValue<long>(), buf.Since(0, 2)[0].Seq);
        Assert.Equal(a["latest3"]!.AsArray().Select(n => n!.GetValue<long>()), buf.Latest(3).Select(f => f.Seq));

        buf.Clear();
        var c = v["afterClear"]!;
        Assert.Equal(c["oldest"]!.GetValue<long>(), buf.OldestSeq);
        Assert.Equal(c["last"]!.GetValue<long>(), buf.LastSeq);
        Assert.Equal(c["len"]!.GetValue<int>(), buf.Count);
        Assert.Equal(c["gap0"]!.GetValue<bool>(), buf.HasGap(0));

        for (var i = 0; i < 3; i++)
        {
            buf.Append(Mark(i));
        }

        var m = v["afterMore"]!;
        Assert.Equal(m["oldest"]!.GetValue<long>(), buf.OldestSeq);
        Assert.Equal(m["gap0"]!.GetValue<bool>(), buf.HasGap(0));
        Assert.Equal(m["gap100"]!.GetValue<bool>(), buf.HasGap(100));
        Assert.Equal(m["since130"]!.AsArray().Select(n => n!.GetValue<long>()), buf.Since(130).Select(f => f.Seq));
    }

    /// <summary>
    /// Capacity limits are enforced.
    /// </summary>
    [Theory]
    [InlineData(99)]
    [InlineData(1_000_001)]
    public void CapacityIsValidated(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameBuffer(capacity));
    }

    /// <summary>
    /// Get returns stored frames by sequence number only.
    /// </summary>
    [Fact]
    public void GetFindsOnlyStoredFrames()
    {
        var buf = new FrameBuffer(100);
        for (var i = 0; i < 150; i++)
        {
            buf.Append(Mark(i));
        }

        Assert.Null(buf.Get(50));
        Assert.Equal(51, buf.Get(51)!.Seq);
        Assert.Equal(150, buf.Get(150)!.Seq);
        Assert.Null(buf.Get(151));
    }
}

/// <summary>
/// Device registry LRU.
/// </summary>
public class DeviceRegistryTests
{
    /// <summary>
    /// With a limit of three, the least recently seen devices are dropped (same survivors as Python).
    /// </summary>
    [Fact]
    public void LruMatchesPython()
    {
        var v = Vectors.Load("storage.json")["lru"]!;
        var registry = new DeviceRegistry(v["limit"]!.GetValue<int>());
        var decoder = new Decoder();
        decoder.SetContext(new DecodeContext(Gen: 1));
        for (var i = 0; i < 5; i++)
        {
            byte[] payload = [(byte)i, 0, 0, 0, 0, 0, 2, 1, 6];
            var hex = "D6BE898E" + "00" + payload.Length.ToString("X2") + Convert.ToHexString(payload) + "ABCDEF";
            registry.Update(decoder.DecodeLine($"B {1000 * (i + 1)} 37 -60 1 01 0 {hex}", 1_700_000_000_000_000 + 1000 * i)![0]);
        }

        var (entries, total) = registry.Query(limit: 10);
        Assert.Equal(v["total"]!.GetValue<int>(), total);
        Assert.Equal(v["ids"]!.AsArray().Select(n => n!.GetValue<string>()), entries.Select(e => e.Id));
    }
}
