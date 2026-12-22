// Tests of the dissector framework: builder limits, cursor bounds, registry selection and pipeline containment.

using BleSnifferStudio.Dissection;
using Microsoft.Extensions.Logging.Abstractions;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Framework tests that need no BLE knowledge.
/// </summary>
public class FrameworkTests
{
    // Dissector with a scripted behaviour.
    private sealed class Script(string id, Func<DissectInput, FieldTreeBuilder, DissectResult> body, Confidence confidence = Confidence.None) : IHeuristicDissector
    {
        public DissectorInfo Info { get; } = new(id, id);

        public Confidence Probe(in DissectInput input) => confidence;

        public DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree) => body(input, tree);
    }

    private sealed class Module(string table, string key, IDissector dissector, bool heuristic = false) : IDissectorModule
    {
        public void Register(IDissectorRegistrar registrar)
        {
            if (heuristic)
            {
                registrar.RegisterHeuristic(table, (IHeuristicDissector)dissector);
            }
            else
            {
                registrar.Register(table, key, dissector);
            }
        }
    }

    private static readonly DissectContext Ctx = new("ble", "", null, null, true, null);

    private static DissectionPipeline Pipeline(TestClock clock, bool strict, params IDissectorModule[] modules)
    {
        var registry = new DissectorRegistry();
        foreach (var module in modules)
        {
            registry.Add(module);
        }

        return new DissectionPipeline(registry, clock, NullLogger.Instance, null, strict);
    }

    [Fact]
    public void BuilderStopsAtTheNodeBudgetAndSaysSo()
    {
        var tree = new FieldTreeBuilder(4, new Budget(MaxNodes: 10));
        for (var i = 0; i < 50; i++)
        {
            tree.Add("n" + i);
        }

        var result = tree.Build(new byte[4], 1);
        Assert.True(result.Limited);
        Assert.True(result.NodeCount <= 12);
    }

    [Fact]
    public void StrictBuilderRejectsRangesOutsideTheFrameButTheNormalOneClamps()
    {
        var bad = new ByteRange(0, 2, 10);
        var strict = new FieldTreeBuilder(4, null, true);
        Assert.ThrowsAny<Exception>(() => strict.Add("x", null, default, null, bad));
        var lenient = new FieldTreeBuilder(4);
        lenient.Add("x", null, default, null, bad);
        var node = lenient.Build(new byte[4], 1).Roots.Single();
        Assert.True(node.Range is null || node.Range.Value.End <= 4);
    }

    [Fact]
    public void CursorNeverReadsPastTheEnd()
    {
        var tree = new FieldTreeBuilder(2);
        var cursor = new Cursor([1, 2], 0, 0, tree);
        Assert.True(cursor.U16("a", "a", out _));
        Assert.False(cursor.U8("b", "b", out _));
        Assert.False(cursor.U32("c", "c", out _));
        Assert.False(cursor.Short("more data", 4)); // reports the missing bytes as a truncated node
        Assert.Contains(tree.Build([1, 2], 1).Roots, n => n.Flags.HasFlag(NodeFlags.Truncated));
    }

    [Fact]
    public void RegistrySelectsOverrideBeforeExactBeforeHeuristicAndNoneDisables()
    {
        var exact = new Script("exact", (_, _) => default);
        var heuristic = new Script("heur", (_, _) => default, Confidence.Strong);
        var forced = new Script("forced", (_, _) => default);
        var registry = new DissectorRegistry();
        registry.Add(new Module("t", "k", exact));
        registry.Add(new Module("t", "", heuristic, true));
        registry.Add(new Module("t", "z", forced));
        var input = new DissectInput(0, new byte[4], 0, 4, Ctx);

        Assert.Equal("exact", registry.Select("t", "k", input)!.Dissector.Info.Id);
        Assert.Equal("heur", registry.Select("t", "other", input)!.Dissector.Info.Id);
        registry.SetOverride("t", "k", "forced");
        Assert.Equal("forced", registry.Select("t", "k", input)!.Dissector.Info.Id);
        registry.SetOverride("t", "k", DissectorRegistry.None);
        Assert.Null(registry.Select("t", "k", input));
    }

    [Fact]
    public void ThrowingDissectorBecomesAnErrorNodeAndIsDisabledAfterRepeatedFailures()
    {
        var clock = new TestClock();
        var bad = new Script("bad", (_, _) => throw new InvalidOperationException("boom"));
        var pipeline = Pipeline(clock, false, new Module("frame", "ble", bad));
        for (var i = 0; i < 25; i++)
        {
            var frame = pipeline.Dissect(i, new byte[8], Ctx, "frame", "ble");
            Assert.True(frame.Flags.HasFlag(NodeFlags.Error));
        }

        var stats = pipeline.Stats();
        Assert.Contains("bad", stats.Disabled);
        Assert.True(stats.Errors >= 20);
    }

    [Fact]
    public void ErrorsOutsideTheWindowDoNotDisableADissector()
    {
        var clock = new TestClock();
        var bad = new Script("bad", (_, _) => throw new InvalidOperationException("boom"));
        var pipeline = Pipeline(clock, false, new Module("frame", "ble", bad));
        for (var i = 0; i < 40; i++)
        {
            pipeline.Dissect(i, new byte[8], Ctx, "frame", "ble");
            clock.Advance(10_000_000); // 10 s between errors: never 20 within a minute
        }

        Assert.Empty(pipeline.Stats().Disabled);
    }

    [Fact]
    public void ACycleBetweenDissectorsIsBounded()
    {
        var loop = new Script("loop", (i, _) => new DissectResult(new NextLayer("frame", "ble", i.Buffer, i.Offset, i.Length)));
        var pipeline = Pipeline(new TestClock(), false, new Module("frame", "ble", loop));
        var frame = pipeline.Dissect(1, new byte[8], Ctx, "frame", "ble");
        Assert.NotNull(frame);
    }

    [Fact]
    public void UuidRoundTripsShortAndLongForms()
    {
        Assert.True(Uuid.TryParse("2A00", out var shortUuid));
        Assert.Equal((ushort)0x2A00, shortUuid.Short16);
        Assert.Equal(shortUuid, Uuid.FromShort(0x2A00));
        Assert.True(Uuid.TryParse("0000180F-0000-1000-8000-00805F9B34FB", out var expanded));
        Assert.Equal((ushort)0x180F, expanded.Short16);
        Assert.True(Uuid.TryRead(Convert.FromHexString("0102030405060708090A0B0C0D0E0F10"), out var vendor));
        Assert.Null(vendor.Short16);
        Assert.Equal("100F0E0D-0C0B-0A09-0807-060504030201", vendor.ToString(), true);
        Assert.False(Uuid.TryParse("not a uuid", out _));
    }
}
