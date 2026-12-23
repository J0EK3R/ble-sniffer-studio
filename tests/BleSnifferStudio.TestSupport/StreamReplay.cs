// Replays an event stream of the golden vectors (stream-*.json) through the C# decoder.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Model;
using BleSnifferStudio.Protocol;
using BleSnifferStudio.Storage;
using Xunit;

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// Result of a replay: the frames in the ring buffer.
/// </summary>
public sealed class ReplayResult
{
    /// <summary>
    /// The vector file content.
    /// </summary>
    public required JsonNode Vector { get; init; }

    /// <summary>
    /// Frames in sequence order.
    /// </summary>
    public required List<Frame> Frames { get; init; }
}

/// <summary>
/// Event replay.
/// </summary>
public static class StreamReplay
{
    /// <summary>
    /// Loads <paramref name="file"/> and decodes its events with a fresh decoder and buffer.
    /// </summary>
    public static ReplayResult Run(string file)
    {
        var vector = Vectors.Load(file);
        var decoder = new Decoder();
        var buffer = new FrameBuffer(1000);
        foreach (var ev in vector["events"]!.AsArray())
        {
            if (ev!["config"] is JsonObject update)
            {
                var config = new SnifferConfig().Merge(update);
                decoder.SetContext(config.ToDecodeContext(ev["gen"]!.GetValue<int>()));
                decoder.ResetTimebase();
                Assert.Equal(ev["commands"]!.AsArray().Select(c => c!.GetValue<string>()), config.BuildCommands());
            }
            else if (ev["mark"] is { } label)
            {
                var frame = decoder.HostFrame(FrameKinds.Mark, ev["rx_us"]!.GetValue<long>());
                frame.Label = label.GetValue<string>();
                buffer.Append(frame);
            }
            else
            {
                var frames = decoder.DecodeLine(ev["line"]!.GetValue<string>(), ev["rx_us"]!.GetValue<long>());
                Assert.Equal(ev["decoded"]?.GetValue<int>(), frames?.Count);
                foreach (var f in frames ?? [])
                {
                    buffer.Append(f);
                }
            }
        }

        return new ReplayResult { Vector = vector, Frames = buffer.Since(0) };
    }
}
