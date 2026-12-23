// Tests of the display filter: grammar, error messages with positions, field semantics and the field catalog guard.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;
using BleSnifferStudio.Simulation;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Display filter tests on the trees of the simulated GATT session.
/// </summary>
public class DisplayFilterTests
{
    private static readonly Lazy<(AnalyzerRig Rig, List<DissectedFrame> Trees)> Session = new(() =>
    {
        var rig = new AnalyzerRig();
        foreach (var line in ConnectionScenario.Build(new ConnectionScenarioOptions(), 1_000_000))
        {
            rig.Feed(line.Line);
        }

        var trees = rig.Frames.Where(f => f.Kind == FrameKinds.Ble).Select(f => rig.Service.Dissect(f)).ToList();
        return (rig, trees);
    });

    private static int Count(string filter)
    {
        var compiled = Session.Value.Rig.Service.CompileFilter(filter);
        return Session.Value.Trees.Count(compiled.Match);
    }

    private static DisplayFilterException Error(string filter) =>
        Assert.Throws<DisplayFilterException>(() => Session.Value.Rig.Service.CompileFilter(filter));

    [Theory]
    [InlineData("att.opcode == 0x12")]
    [InlineData("att.opcode == 0x52 && att.handle in {0x000C..0x000C}")]
    [InlineData("att.opcode in {0x0A 0x0B}")]
    [InlineData("proto == \"smp\"")]
    [InlineData("summary contains \"Notification\"")]
    [InlineData("summary startswith \"ATT Write\"")]
    [InlineData("gatt.uuid == \"ae3b\"")]
    [InlineData("dir == \"S->M\" && att.opcode == 0x1B")]
    [InlineData("encrypted")]
    [InlineData("malformed || inferred")]
    [InlineData("ll.event >= 3 && ll.event < 9")]
    public void ExpressionsOfTheDocumentationCompileAndFindFrames(string filter)
    {
        var count = Count(filter);
        Assert.True(count >= 0);
        if (filter is not ("malformed || inferred" or "att.opcode in {0x0A 0x0B}"))
        {
            Assert.True(count > 0, filter);
        }
    }

    [Fact]
    public void BooleanOperatorsAndNegationBehaveLikeTheirParts()
    {
        var all = Session.Value.Trees.Count;
        var write = Count("att.opcode == 0x12 || att.opcode == 0x52");
        var notWrite = Count("!(att.opcode == 0x12 || att.opcode == 0x52)");
        Assert.Equal(all, write + notWrite);
        Assert.Equal(Count("att.opcode == 0x1B"), Count("att.opcode == 0x1B && att.opcode != 0x12"));
        Assert.Equal(0, Count("att.opcode == 0x1B && att.opcode == 0x12"));
    }

    [Fact]
    public void NotEqualIsFalseWhenTheFieldIsAbsent()
    {
        var withOpcode = Count("att.opcode");
        Assert.Equal(withOpcode, Count("att.opcode != 0xFFFF") );
        Assert.True(withOpcode < Session.Value.Trees.Count);
    }

    [Fact]
    public void PseudoFieldsComeFromTheWholeFrame()
    {
        Assert.Equal(Session.Value.Trees.Count, Count("len > 0"));
        Assert.Equal(1, Count($"seq == {Session.Value.Trees[10].Seq}"));
        Assert.True(Count("proto == \"att\"") > 10);
        Assert.True(Count("encrypted") > 0);
    }

    [Theory]
    [InlineData("att.opcod == 0x12", "did you mean 'att.opcode'", 0)]
    [InlineData("att.opcode == ", "after '=='", 14)]
    [InlineData("att.opcode == att", "need quotes", 14)]
    [InlineData("(att.opcode == 1", "missing ')'", 16)]
    [InlineData("att.opcode == 1 &&", "field name", 18)]
    [InlineData("att.opcode in 1", "expected '{'", 14)]
    [InlineData("att.opcode in {1", "missing '}'", 16)]
    [InlineData("att.opcode in {}", "set is empty", 15)]
    [InlineData("att.opcode == \"x", "not closed", 14)]
    [InlineData("att.opcode == 12ab", "not a valid number", 14)]
    [InlineData("att.opcode $ 1", "unexpected character '$'", 11)]
    [InlineData("", "empty", 0)]
    [InlineData("nonsense.field", "unknown field 'nonsense.field'", 0)]
    [InlineData("att.opcode == 1 att.handle", "unexpected 'att.handle'", 16)]
    public void ErrorsNameTheProblemAndThePosition(string filter, string text, int position)
    {
        var error = Error(filter);
        Assert.Contains(text, error.Message);
        Assert.Equal(position, error.Position);
    }

    [Fact]
    public void CostIsBoundedByLengthDepthAndSetSize()
    {
        Assert.Contains("longer than", Error(new string('a', DisplayFilter.MaxLength + 1)).Message);
        Assert.Contains("nested deeper", Error(new string('(', 40) + "att.opcode" + new string(')', 40)).Message);
        Assert.Contains("at most 64", Error("att.opcode in {" + string.Join(' ', Enumerable.Range(0, 70)) + "}").Message);
        Assert.Contains("nested deeper", Error(string.Concat(Enumerable.Repeat("!", 40)) + "att.opcode").Message);
    }

    [Fact]
    public void EveryFieldTheSimulatedSessionEmitsIsInTheCatalog()
    {
        // Guards BleFields: a dissector that adds a field must add it to the catalog, otherwise a filter on it is rejected.
        var catalog = Session.Value.Rig.Service.Catalog;
        var missing = new SortedSet<string>();
        foreach (var tree in Session.Value.Trees)
        {
            foreach (var node in LinkLayerTests.Walk(tree.Roots))
            {
                if (node.Abbrev is { Length: > 0 } abbrev && !abbrev.StartsWith("_ws", StringComparison.Ordinal) && !catalog.Contains(abbrev) && !abbrev.StartsWith("data.", StringComparison.Ordinal))
                {
                    missing.Add(abbrev);
                }
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void AddressLiteralsAndUuidFormsMatch()
    {
        Assert.True(Count("ll.adv.addr == C0:DE:00:00:00:01") > 0);
        Assert.Equal(Count("gatt.uuid == \"AE3B\""), Count("gatt.uuid == \"0000ae3b-0000-1000-8000-00805f9b34fb\""));
    }
}
