// Tests that summaries leaving the tree (export lines) keep the marks of doubtful content.

using BleSnifferStudio.Dissection;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Core.Tests.Dissection;

/// <summary>
/// A frame with a CRC error carries a warning in the tree; the export formats must show it, a clean frame must not.
/// </summary>
public class DoubtTests
{
    private static (BleSnifferStudio.Model.Frame Frame, DissectedFrame Tree) Dissect(string flags)
    {
        var rig = new AnalyzerRig();
        var frame = rig.Feed($"B 1000 37 -50 1 {flags} 0 " + Lines.AdvIndTest)!;
        return (frame, rig.Service.Dissect(frame));
    }

    [Fact]
    public void ExportLinesCarryTheDoubtMarks()
    {
        var (frame, tree) = Dissect("00"); // CRC error
        Assert.Contains("\"flags\":[\"warning\"]", DecodedExport.Line("jsonl", frame, tree));
        Assert.EndsWith("  [warning]", DecodedExport.Line("text", frame, tree));
        Assert.EndsWith(",warning", DecodedExport.Line("csv", frame, tree));
    }

    [Fact]
    public void CleanFramesHaveNoMarks()
    {
        var (frame, tree) = Dissect("01");
        Assert.DoesNotContain("flags", DecodedExport.Line("jsonl", frame, tree));
        Assert.DoesNotContain("[", DecodedExport.Line("text", frame, tree));
        Assert.EndsWith(",", DecodedExport.Line("csv", frame, tree));
    }

    [Fact]
    public void CsvCellsStartingWithATabOrAFormulaCharacterAreNeutralised()
    {
        var rig = new AnalyzerRig();
        var frame = rig.Feed("B 1000 37 -50 1 01 0 " + Lines.AdvIndTest)!;
        var tree = rig.Service.Dissect(frame);
        foreach (var lead in new[] { "\t", "=", "+", "-", "@" })
        {
            var line = DecodedExport.Line("csv", frame, new DissectedFrame(tree.Seq, tree.Data, tree.Buffers, tree.Roots, lead + "x", tree.Protocol, tree.Flags, tree.NodeCount, tree.Limited));
            Assert.Contains(",\"'" + lead + "x\"", line);
        }
    }
}
