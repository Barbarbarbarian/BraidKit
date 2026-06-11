using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.IO;

public class GenBankReaderTests
{
    private static readonly string GenomeDir = @"C:\Users\ZongYao\Documents\Dev\BinToolkit\Samples\Genome";

    [Fact]
    public void Read_HivGb_ParsesMetadata()
    {
        var records = GenBankReader.Read(Path.Combine(GenomeDir, "HIV.gb"));
        var rec = Assert.Single(records);

        Assert.Equal("AF033819", rec.Locus);
        Assert.Equal(9181, rec.SequenceLength);
        Assert.Equal("RNA", rec.MoleculeType);
        Assert.Equal("linear", rec.Topology);
        Assert.Equal("AF033819", rec.Accession);
        Assert.Equal("AF033819.3", rec.Version);
        Assert.Contains("HIV-1, complete genome", rec.Definition);
    }

    [Fact]
    public void Read_HivGb_ExtractsSequence()
    {
        var records = GenBankReader.Read(Path.Combine(GenomeDir, "HIV.gb"));
        var rec = Assert.Single(records);

        Assert.Equal(9181, rec.Sequence.Length);
        Assert.Equal(SequenceType.DNA, rec.Type);

        var display = NucleotideHelper.ToString(rec.Sequence.AsSpan(0, 30));
        Assert.Equal("GGTCTCTCTGGTTAGACCAGATCTGAGCCT", display);
    }

    [Fact]
    public void Read_HivGb_ParsesFeatures()
    {
        var records = GenBankReader.Read(Path.Combine(GenomeDir, "HIV.gb"));
        var rec = Assert.Single(records);

        Assert.True(rec.Features.Count > 10, $"Expected >10 features, got {rec.Features.Count}");

        var gagCds = rec.Features.FirstOrDefault(f => f.Type == "CDS" && f.Gene == "gag");
        Assert.NotNull(gagCds);
        Assert.Equal("Gag", gagCds.Product);
        Assert.Equal("AAC82593.1", gagCds.ProteinId);
        Assert.NotNull(gagCds.Translation);
        Assert.True(gagCds.Translation.Length > 400, $"Gag protein too short: {gagCds.Translation.Length}");
        Assert.Equal("M", gagCds.Translation[..1]);
    }

    [Fact]
    public void Read_HivGb_ToSequenceRecord()
    {
        var records = GenBankReader.Read(Path.Combine(GenomeDir, "HIV.gb"));
        var rec = Assert.Single(records);
        var sr = rec.ToSequenceRecord();

        Assert.Equal("AF033819 HIV-1, complete genome.", sr.Header);
        Assert.Equal(SequenceType.DNA, sr.Type);
        Assert.Equal(9181, sr.Length);
    }

    [Fact]
    public void Read_FivGb_ParsesCorrectly()
    {
        var records = GenBankReader.Read(Path.Combine(GenomeDir, "FIV.gb"));
        var rec = Assert.Single(records);

        Assert.Equal("FIVCG", rec.Locus);
        Assert.True(rec.Sequence.Length > 9000);
        Assert.True(rec.Features.Count > 5);
    }

    [Fact]
    public void Read_Hiv2Gb_ParsesCorrectly()
    {
        var records = GenBankReader.Read(Path.Combine(GenomeDir, "HIV2.gb"));
        var rec = Assert.Single(records);

        Assert.True(rec.Sequence.Length > 9000);
        Assert.NotNull(rec.Accession);
        Assert.NotEmpty(rec.Features);
    }

    [Fact]
    public void DetectFormat_Gb_ReturnsGenBank()
    {
        Assert.Equal("genbank", SequenceReader.DetectFormat("seq.gb"));
        Assert.Equal("genbank", SequenceReader.DetectFormat("seq.gbk"));
        Assert.Equal("genbank", SequenceReader.DetectFormat("seq.genbank"));
    }

    [Fact]
    public void SequenceReader_ReadGbFile_ReturnsSequenceRecord()
    {
        var records = SequenceReader.Read(Path.Combine(GenomeDir, "HIV.gb")).ToList();
        var rec = Assert.Single(records);

        Assert.Equal(SequenceType.DNA, rec.Type);
        Assert.Equal(9181, rec.Length);
        Assert.Contains("HIV-1", rec.Header);
    }
}
