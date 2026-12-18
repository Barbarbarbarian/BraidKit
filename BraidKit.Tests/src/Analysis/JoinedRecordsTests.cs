using BraidKit.Core.Analysis;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Coordinate-mapping tests for the multi-record join construction (BK-5/BK-6): with a 150N
/// spacer, every joined-coordinate boundary — contig interior, contig edge, spacer interior,
/// next contig start — must map back to the right source record and 1-based local position.
/// </summary>
public class JoinedRecordsTests
{
    private static SequenceRecord Rec(string header, int length) => new(
        header, Enumerable.Repeat((byte)Nucleotide.A, length).ToArray(), type: SequenceType.DNA);

    [Fact]
    public void Join_Length_IsSequencePlusSpacers()
    {
        var joined = JoinedRecords.Join([Rec("a", 10), Rec("b", 20), Rec("c", 30)], spacerLength: 4);

        Assert.Equal(10 + 4 + 20 + 4 + 30, joined.Sequence.Length);
    }

    [Fact]
    public void Locate_MapsBoundaries_Correctly()
    {
        var joined = JoinedRecords.Join([Rec("ctg1", 10), Rec("ctg2", 20)], spacerLength: 150);

        Assert.Equal(("ctg1", 1), joined.Locate(0));
        Assert.Equal(("ctg1", 10), joined.Locate(9));
        Assert.Null(joined.Locate(10));            // spacer interior
        Assert.Null(joined.Locate(159));           // last spacer base
        Assert.Equal(("ctg2", 1), joined.Locate(160));
        Assert.Equal(("ctg2", 20), joined.Locate(179));
        Assert.Null(joined.Locate(180));           // past the end
    }

    [Fact]
    public void TouchesSpacer_DetectsSpans()
    {
        var joined = JoinedRecords.Join([Rec("a", 10), Rec("b", 10)], spacerLength: 150);

        Assert.False(joined.TouchesSpacer(0, 10));     // wholly contig 1
        Assert.True(joined.TouchesSpacer(5, 10));      // straddles into spacer
        Assert.True(joined.TouchesSpacer(100, 20));    // wholly spacer
        Assert.False(joined.TouchesSpacer(170, 10));   // wholly contig 2
    }

    [Fact]
    public void FormatSpan_SpansRecords_WhenLengthCrossesBoundary()
    {
        var joined = JoinedRecords.Join([Rec("ctg1", 10), Rec("ctg2", 10)], spacerLength: 150);

        Assert.Equal("ctg1:1-ctg1:10", joined.FormatSpan(0, 10));
        Assert.Equal("ctg2:5-ctg2:10", joined.FormatSpan(164, 6));
        Assert.Equal("(spacer)", joined.FormatSpan(100, 10));
    }

    [Fact]
    public void DisplayName_FallsBackToRecordIndex_WithoutHeader()
    {
        var joined = JoinedRecords.Join([Rec("", 5), Rec(null!, 5)], spacerLength: 3);

        Assert.Equal(("record1", 1), joined.Locate(0));
        Assert.Equal(("record2", 1), joined.Locate(8));
    }

    [Fact]
    public void Join_RejectsProtein()
    {
        var prot = new SequenceRecord("p", [(byte)'A'], type: SequenceType.Protein);

        var ex = Assert.Throws<InvalidOperationException>(() => JoinedRecords.Join([prot]));

        Assert.Contains("nucleotide", ex.Message);
    }
}
