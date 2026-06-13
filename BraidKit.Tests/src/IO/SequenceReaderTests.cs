using System.IO;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.IO;

public class SequenceReaderTests : IDisposable
{
    private readonly string _tmpDir;

    public SequenceReaderTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_sr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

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

    [Fact]
    public void DetectCds_OrfWithStop_IsDetected()
    {
        var seq = "ATG" + string.Concat(Enumerable.Repeat("GCA", 100)) + "TAA"; // 306 bp, complete
        var cds = SequenceReader.DetectCds(NucleotideHelper.Parse(seq));
        Assert.NotNull(cds);
    }

    [Fact]
    public void DetectCds_StoplessOrf_ReturnsNull()
    {
        // ATG with ≥300bp of codons but NO in-frame stop codon — not a real CDS.
        var seq = "ATG" + string.Concat(Enumerable.Repeat("GCA", 100)); // 303 bp, no stop
        var cds = SequenceReader.DetectCds(NucleotideHelper.Parse(seq));
        Assert.Null(cds);
    }

    [Fact]
    public void GenBank_RnaRecord_DetectedAsRna_AndMultilineDefinition()
    {
        var gb = """
LOCUS       NM_TEST 12 bp RNA linear
DEFINITION  Test RNA molecule
            with a continuation line.
ACCESSION   NM_TEST
VERSION     NM_TEST.1
ORIGIN
        1 augcgucaugcg
//
""";
        var records = GenBankReader.Read(new StringReader(gb))
            .Where(r => r.Sequence.Length > 0)
            .ToList();
        var rec = Assert.Single(records);
        Assert.Equal(SequenceType.RNA, rec.Type);                 // M5: U -> RNA, not DNA
        Assert.Contains("with a continuation line", rec.Definition ?? ""); // M5: multi-line field
    }

    [Fact]
    public void ReadRegion_Cds_DetectsForwardStrandCds()
    {
        var orf = "ATG" + string.Concat(Enumerable.Repeat("GCA", 100)) + "TAA"; // 306 bp
        var path = Path.Combine(_tmpDir, "fwd.fasta");
        File.WriteAllText(path, $">fwd\n{orf}\n");

        var rec = SequenceReader.ReadRegion(path, cds: true).Single();

        Assert.Equal('+', rec.Strand);
        Assert.Contains("[CDS", rec.Header ?? "");
        // Extracted CDS is sense (5'->3'), so it starts with ATG.
        Assert.Equal((byte)Nucleotide.A, rec.Sequence[0]);
        Assert.Equal((byte)Nucleotide.T, rec.Sequence[1]);
        Assert.Equal((byte)Nucleotide.G, rec.Sequence[2]);
    }

    [Fact]
    public void ReadRegion_Cds_DetectsReverseStrandCds()
    {
        // The reverse complement of a forward ORF: the ORF now lies on the minus strand,
        // which the forward-only detector used to miss entirely.
        var orf = "ATG" + string.Concat(Enumerable.Repeat("GCA", 100)) + "TAA";
        var rcBytes = NucleotideHelper.GetReverseComplement(NucleotideHelper.Parse(orf));
        var path = Path.Combine(_tmpDir, "rev.fasta");
        File.WriteAllText(path, $">rev\n{NucleotideHelper.ToString(rcBytes, SequenceType.DNA)}\n");

        var rec = SequenceReader.ReadRegion(path, cds: true).Single();

        Assert.Equal('-', rec.Strand);                  // detected on the minus strand
        Assert.Contains("[CDS", rec.Header ?? "");
        // cdsSeq is read from the RC -> sense (5'->3'), so it starts with ATG.
        Assert.Equal((byte)Nucleotide.A, rec.Sequence[0]);
        Assert.Equal((byte)Nucleotide.T, rec.Sequence[1]);
        Assert.Equal((byte)Nucleotide.G, rec.Sequence[2]);
    }
}
