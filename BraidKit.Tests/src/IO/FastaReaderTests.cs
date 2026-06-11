using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.IO;

public class FastaReaderTests
{
    [Fact]
    public void Read_SingleRecord_ReturnsCorrectData()
    {
        var text = ">test\nATGC\nATGC\n";
        using var reader = new StringReader(text);
        var records = FastaReader.Read(reader).ToList();

        Assert.Single(records);
        Assert.Equal("test", records[0].Header);
        Assert.Equal("ATGCATGC", NucleotideHelper.ToString(records[0].Sequence));
        Assert.Equal(SequenceType.DNA, records[0].Type);
    }

    [Fact]
    public void Read_MultipleRecords_ReturnsAll()
    {
        var text = ">seq1\nAAAA\n>seq2\nCCCC\n>seq3\nGGGG\n";
        using var reader = new StringReader(text);
        var records = FastaReader.Read(reader).ToList();

        Assert.Equal(3, records.Count);
        Assert.Equal("seq1", records[0].Header);
        Assert.Equal("seq2", records[1].Header);
        Assert.Equal("seq3", records[2].Header);
        Assert.Equal("AAAA", NucleotideHelper.ToString(records[0].Sequence));
        Assert.Equal("CCCC", NucleotideHelper.ToString(records[1].Sequence));
        Assert.Equal("GGGG", NucleotideHelper.ToString(records[2].Sequence));
    }

    [Fact]
    public void Read_ProteinSequence_DetectsType()
    {
        var text = ">protein\nACDEFGHIKLMNPQRSTVWY\n";
        using var reader = new StringReader(text);
        var records = FastaReader.Read(reader).ToList();

        Assert.Single(records);
        Assert.Equal(SequenceType.Protein, records[0].Type);
    }

    [Fact]
    public void Read_MultiLineSequence_JoinsLines()
    {
        var text = ">multi\nATGC\nGCTA\nTAGC\n";
        using var reader = new StringReader(text);
        var records = FastaReader.Read(reader).ToList();

        Assert.Single(records);
        Assert.Equal("ATGCGCTATAGC", NucleotideHelper.ToString(records[0].Sequence));
    }

    [Fact]
    public void Read_HeaderWithSpaces_Trims()
    {
        var text = ">  header with spaces  \nATGC\n";
        using var reader = new StringReader(text);
        var records = FastaReader.Read(reader).ToList();

        Assert.Single(records);
        Assert.Equal("header with spaces", records[0].Header);
    }

    [Fact]
    public void Read_EmptyFile_ReturnsEmpty()
    {
        var text = "";
        using var reader = new StringReader(text);
        var records = FastaReader.Read(reader).ToList();
        Assert.Empty(records);
    }

    [Fact]
    public void Read_FileWithComments_IgnoresEmptyLines()
    {
        var text = ">seq1\nATGC\n\n>seq2\nCGTA\n";
        using var reader = new StringReader(text);
        var records = FastaReader.Read(reader).ToList();
        Assert.Equal(2, records.Count);
    }
}
