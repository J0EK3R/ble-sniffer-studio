// Robustness tests: truncated and bit-flipped packets must never break the analyzer or the (strict) tree builder.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Fuzz style tests with a fixed seed, so a failure is reproducible.
/// </summary>
public class RobustnessTests
{
    [Fact]
    public void TruncatedAndFlippedFramesNeverThrow()
    {
        var rig = new AnalyzerRig();
        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions(), 1_000_000))
        {
            rig.Feed(line.Line);
        }

        var random = new Random(20261222);
        foreach (var frame in rig.Frames.Where(f => f.Kind == FrameKinds.Ble).ToList())
        {
            for (var round = 0; round < 12; round++)
            {
                var data = frame.Data.ToArray();
                if (round % 2 == 0)
                {
                    data = data[..random.Next(0, data.Length + 1)]; // truncation
                }
                else if (data.Length > 0)
                {
                    data[random.Next(data.Length)] ^= (byte)(1 << random.Next(8)); // one flipped bit
                }

                var mutated = new Frame { Kind = frame.Kind, Flags = frame.Flags, Data = data, Link = frame.Link, Seq = frame.Seq };
                var tree = rig.Service.Dissect(mutated); // strict builder: ranges are validated, exceptions would surface here
                Assert.NotNull(tree);
            }
        }

        Assert.Equal(0, rig.Service.Stats().DissectorErrors);
    }

    [Fact]
    public void GarbageStreamKeepsTheAnalyzerAliveAndBounded()
    {
        var rig = new AnalyzerRig();
        rig.Connect();
        var random = new Random(7);
        for (var i = 0; i < 400; i++)
        {
            var payload = new byte[random.Next(0, 30)];
            random.NextBytes(payload);
            rig.Data(random.Next(2) == 0 ? "M->S" : "S->M", random.Next(4), random.Next(2), random.Next(2), payload, random.Next(0, 60));
        }

        Assert.Equal(0, rig.Analyzer.Stats().Errors);
        Assert.True(rig.Service.Connections().Count <= LinkAnalyzer.MaxConnections);
    }
}
