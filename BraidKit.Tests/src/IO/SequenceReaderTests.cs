using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.IO;

public class SequenceReaderTests
{
    [Fact]
    public void ReadFromText_Fasta_DetectsFormat()
    {
        var records = SequenceReader.ReadFromText(">test\nATGC").ToList();
        Assert.Single(records);
        Assert.Equal("test", records[0].Header);
    }

    [Fact]
    public void ReadFromText_Fastq_DetectsFormat()
    {
        var records = SequenceReader.ReadFromText("@test\nATGC\n+\nIIII\n").ToList();
        Assert.Single(records);
        Assert.Equal("test", records[0].Header);
    }

    [Fact]
    public void ReadFromText_PlainText_CreatesSingleRecord()
    {
        var records = SequenceReader.ReadFromText("ATGCATGC").ToList();
        Assert.Single(records);
        Assert.Null(records[0].Header);
        Assert.Equal("ATGCATGC", NucleotideHelper.ToString(records[0].Sequence));
    }

    [Fact]
    public void DetectFormat_ByExtension_ReturnsCorrect()
    {
        Assert.Equal("fasta", SequenceReader.DetectFormat("seq.fa"));
        Assert.Equal("fasta", SequenceReader.DetectFormat("seq.fasta"));
        Assert.Equal("fasta", SequenceReader.DetectFormat("seq.fna"));
        Assert.Equal("fasta", SequenceReader.DetectFormat("seq.faa"));
        Assert.Equal("fastq", SequenceReader.DetectFormat("seq.fq"));
        Assert.Equal("fastq", SequenceReader.DetectFormat("seq.fastq"));
    }
}
