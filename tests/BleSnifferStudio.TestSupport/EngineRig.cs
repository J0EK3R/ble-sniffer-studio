// Test rig: a SnifferEngine wired to a SimulatedDongle with fast reconnect timings and a temporary record directory.

using BleSnifferStudio.Engine;
using BleSnifferStudio.Simulation;

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// Builders for firmware lines used by many tests.
/// </summary>
public static class Lines
{
    /// <summary>
    /// Hex of an advertising LL packet as the firmware reports it.
    /// </summary>
    public static string AdvHex(byte header0, byte[] payload, string crc = "ABCDEF") =>
        "D6BE898E" + header0.ToString("X2") + payload.Length.ToString("X2") + Convert.ToHexString(payload) + crc;

    /// <summary>
    /// ADV_IND of 11:22:33:44:55:66 (random address) with the name "Test".
    /// </summary>
    public static readonly string AdvIndTest = AdvHex(0x40, [.. Convert.FromHexString("665544332211"), 2, 1, 6, 5, 9, .. "Test"u8]);

    /// <summary>
    /// ADV_IND of 66:77:88:99:AA:BB (public address) without a name.
    /// </summary>
    public static readonly string AdvIndNoName = AdvHex(0x00, [.. Convert.FromHexString("BBAA99887766"), 2, 1, 6]);

    /// <summary>
    /// Hex of a data channel packet (access address in display order, e.g. 50655A21).
    /// </summary>
    public static string DataHex(string aa, byte header0, byte[] payload, string crc = "010203")
    {
        var wire = Convert.ToHexString(Convert.FromHexString(aa).Reverse().ToArray());
        return wire + header0.ToString("X2") + payload.Length.ToString("X2") + Convert.ToHexString(payload) + crc;
    }
}

/// <summary>
/// Engine + simulated dongle + temp directory; disposes everything.
/// </summary>
public sealed class EngineRig : IAsyncDisposable
{
    private EngineRig(SimulatedDongle dongle, SnifferEngine engine, string dir)
    {
        Dongle = dongle;
        Engine = engine;
        Dir = dir;
    }

    /// <summary>
    /// The simulated device.
    /// </summary>
    public SimulatedDongle Dongle { get; }

    /// <summary>
    /// The engine under test.
    /// </summary>
    public SnifferEngine Engine { get; }

    /// <summary>
    /// Temporary record directory.
    /// </summary>
    public string Dir { get; }

    /// <summary>
    /// Creates the rig; with <paramref name="waitConnected"/> it returns after the first on-connect apply finished.
    /// </summary>
    public static async Task<EngineRig> CreateAsync(bool waitConnected = true, string version = "2.1.0", int bufferFrames = 20000,
        IClock? clock = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bss-rig-" + Guid.NewGuid().ToString("N"));
        var dongle = new SimulatedDongle(version);
        var engine = new SnifferEngine(dongle, () => "SIM0",
            new EngineOptions
            {
                BufferFrames = bufferFrames, RecordDir = dir, RetryInitial = TimeSpan.FromMilliseconds(30),
                RetryMax = TimeSpan.FromMilliseconds(100),
            }, clock);
        engine.Open();
        var rig = new EngineRig(dongle, engine, dir);
        if (waitConnected)
        {
            await rig.WaitSettledAsync();
        }

        return rig;
    }

    /// <summary>
    /// Waits until the link is connected and the on-connect apply is over.
    /// </summary>
    public async Task WaitSettledAsync(int timeoutMs = 5000)
    {
        if (!await Polling.UntilAsync(() => Engine.Settled, timeoutMs))
        {
            throw new TimeoutException("engine did not settle");
        }
    }

    /// <summary>
    /// Waits until the engine buffered a frame with at least the given sequence number.
    /// </summary>
    public Task<bool> WaitSeqAsync(long seq) => Polling.UntilAsync(() => Engine.LastSeq >= seq);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Engine.DisposeAsync();
        if (Directory.Exists(Dir))
        {
            Directory.Delete(Dir, true);
        }
    }
}
