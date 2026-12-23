// Recording with several dongles: one pcapng file with one interface per dongle and link type.

using System.Text.Json.Nodes;
using BleSnifferStudio.Recording;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class MultiRecordingTests
{
    private static readonly string Adv = Lines.AdvIndTest;

    private static async Task<MultiRig> BleAndXnAsync()
    {
        var rig = await MultiRig.CreateAsync(2);
        await rig.Engine.ConfigureAsync(new JsonObject { ["mode"] = "ble", ["adv_channels"] = "37" }, true, "d1");
        await rig.Engine.ConfigureAsync(new JsonObject { ["mode"] = "xn297l", ["sync_mode"] = "promiscuous", ["address_length"] = 5 }, true, "d2");
        return rig;
    }

    private static string PathOf(JsonObject result) => result["path"]!.GetValue<string>();

    /// <summary>
    /// A BLE dongle and an XN297L dongle share one pcapng file: two interfaces with their own link types, named by dongle id, and
    /// every packet on the interface of its dongle.
    /// </summary>
    [Fact]
    public async Task MixedDonglesGetOneInterfaceEach()
    {
        await using var rig = await BleAndXnAsync();
        rig.Engine.RecordStart("mixed", "pcapng");
        rig.Set.Dongles[0].EmitBle(10, 37, -50, 1, 0, Adv);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 1)); // one at a time: the readers run on their own threads
        rig.Set.Dongles[1].EmitXn(20, 2, -50, Convert.FromHexString("C1C2C3C4C5"), [0xAD, 1, 2]);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 2));
        rig.Set.Dongles[0].EmitBle(30, 37, -50, 1, 0, Lines.AdvIndNoName);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 3));
        var result = rig.Engine.RecordStop();
        Assert.Equal(3, result["frames"]!.GetValue<int>());
        Assert.Equal(2, result["dongles"]!["d1"]!.GetValue<int>());
        var file = PcapngReader.Read(PathOf(result));
        Assert.Equal(["d1", "d2"], file.Interfaces.Select(i => i.Name));
        Assert.Equal([256, 147], file.Interfaces.Select(i => i.LinkType)); // BLE with phdr, user 0
        Assert.Contains("Dongle 1", file.Interfaces[0].Description);
        Assert.Equal([0, 1, 0], file.Packets.Select(p => p.Interface));
    }

    /// <summary>
    /// An interface is added when its first packet arrives, between the packets already written.
    /// </summary>
    [Fact]
    public async Task InterfacesAreAddedLazily()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 38);
        rig.Engine.RecordStart("lazy", "pcapng");
        rig.Set.Dongles[0].EmitBle(10, 37, -50, 1, 0, Adv);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 1));
        rig.Set.Dongles[1].EmitBle(20, 38, -50, 1, 0, Adv);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 2));
        var file = PcapngReader.Read(PathOf(rig.Engine.RecordStop()));
        Assert.Equal(2, file.Interfaces.Count);
        Assert.True(file.InterfacePositions[1] > file.Packets[0].Position); // the second interface comes after the first packet
    }

    /// <summary>
    /// The dongle argument records one dongle only; classic pcap needs it and writes a single link type.
    /// </summary>
    [Fact]
    public async Task OneDongleOnlyAndClassicPcap()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 38);
        var ex = Assert.Throws<RecordingException>(() => rig.Engine.RecordStart("p", "pcap"));
        Assert.Contains("name a dongle or use pcapng", ex.Message);
        rig.Engine.RecordStart("one", "pcap", "d2");
        rig.Set.Dongles[0].EmitBle(10, 37, -50, 1, 0, Adv);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 1));
        rig.Set.Dongles[1].EmitBle(20, 38, -50, 1, 0, Adv);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 2));
        var result = rig.Engine.RecordStop();
        Assert.Equal(1, result["frames"]!.GetValue<int>());
        Assert.EndsWith(".pcap", PathOf(result));
        Assert.Contains("unknown dongle", Assert.Throws<Config.ConfigException>(() => rig.Engine.RecordStart("x", "pcapng", "nope")).Message);
    }

    /// <summary>
    /// A mode change of one dongle does not end a multi dongle recording (it just gets another interface).
    /// </summary>
    [Fact]
    public async Task AModeChangeKeepsTheRecording()
    {
        await using var rig = await MultiRig.CreateAsync(2);
        await rig.StartBleAsync(37, 38);
        rig.Engine.RecordStart("keep", "pcapng");
        await rig.Engine.ConfigureAsync(new JsonObject { ["mode"] = "xn297l" }, true, "d2");
        Assert.True(rig.Engine.Recorder.IsActive);
        rig.Engine.RecordStop();
    }

    /// <summary>
    /// The export of the ring buffer follows the same rules: mixed kinds are fine in pcapng, pcap refuses several groups.
    /// </summary>
    [Fact]
    public async Task SavePcapWithSeveralDongles()
    {
        await using var rig = await BleAndXnAsync();
        rig.Set.Dongles[0].EmitBle(10, 37, -50, 1, 0, Adv);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 1));
        rig.Set.Dongles[1].EmitXn(20, 2, -50, Convert.FromHexString("C1C2C3C4C5"), [0xAD, 1, 2]);
        Assert.True(await Polling.UntilAsync(() => rig.Engine.LastSeq >= 2));
        var saved = rig.Engine.SavePcap("export", 0, null, null, 100, "pcapng");
        Assert.Equal(2, PcapngReader.Read(PathOf(saved)).Interfaces.Count);
        Assert.Contains("one link type", Assert.Throws<RecordingException>(() => rig.Engine.SavePcap("export2", 0, null, null, 100, "pcap")).Message);
        var one = rig.Engine.SavePcap("export3", 0, null, new JsonObject { ["dongle"] = "d1" }, 100, "pcap");
        Assert.Equal(1, one["frames"]!.GetValue<int>());
    }
}
