using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.IO;

public class FastqReaderTests
{
    [Fact]
    public void Read_SingleRecord_ReturnsCorrectData()
    {
        var text = "@read1\nATGC\n+\nIIII\n";
        using var reader = new StringReader(text);
        var records = FastqReader.Read(reader).ToList();

        Assert.Single(records);
        Assert.Equal("read1", records[0].Header);
        Assert.Equal("ATGC", NucleotideHelper.ToString(records[0].Sequence));
        Assert.Equal(SequenceType.DNA, records[0].Type);
        Assert.NotNull(records[0].Qualities);
        Assert.Equal(4, records[0].Qualities!.Length);
    }

    [Fact]
    public void Read_MultipleRecords_ReturnsAll()
    {
        var text = "@read1\nAAAA\n+\nIIII\n@read2\nCCCC\n+\nJJJJ\n";
        using var reader = new StringReader(text);
        var records = FastqReader.Read(reader).ToList();

        Assert.Equal(2, records.Count);
        Assert.Equal("read1", records[0].Header);
        Assert.Equal("read2", records[1].Header);
    }

    [Fact]
    public void Read_QualityScores_Phred33Correct()
    {
        // '!' = 0, 'I' = 40 - typical Illumina 1.8+
        var text = "@qtest\nAAAA\n+\n!III\n";
        using var reader = new StringReader(text);
        var records = FastqReader.Read(reader).ToList();

        Assert.Single(records);
        Assert.Equal(0, records[0].Qualities![0]);  // '!' - 33 = 0
        Assert.Equal(40, records[0].Qualities![3]); // 'I' - 33 = 40
    }

    [Fact]
    public void Read_LengthMismatch_Throws()
    {
        var text = "@bad\nATGC\n+\nIII\n";
        using var reader = new StringReader(text);
        Assert.Throws<FormatException>(() => FastqReader.Read(reader).ToList());
    }

    [Fact]
    public void Read_MissingPlusLine_Throws()
    {
        var text = "@bad\nATGC\n";
        using var reader = new StringReader(text);
        Assert.Throws<FormatException>(() => FastqReader.Read(reader).ToList());
    }
}
