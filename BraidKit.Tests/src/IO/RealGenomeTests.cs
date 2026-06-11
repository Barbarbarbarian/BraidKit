using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.IO;

public class RealGenomeTests
{
    private static readonly string GenomeDir = @"C:\Users\ZongYao\Documents\Dev\BinToolkit\Samples\Genome";

    [Fact]
    public void Read_HivFasta_ParsesCorrectly()
    {
        var records = SequenceReader.Read(Path.Combine(GenomeDir, "HIV.fasta")).ToList();
        var r = Assert.Single(records);

        Assert.Equal("AF033819.3 HIV-1, complete genome", r.Header);
        Assert.Equal(SequenceType.DNA, r.Type);
        Assert.True(r.Length > 9000, $"Expected >9000bp, got {r.Length}");

        int gc = 0;
        for (int i = 0; i < r.Length; i++)
            if (r.Sequence[i] is 2 or 3) gc++;
        double gcPercent = (double)gc / r.Length * 100;
        Assert.True(gcPercent is > 35 and < 55, $"GC% out of range: {gcPercent:F1}%");

        var prot = TranslationTable.Translate(r.Sequence.AsSpan(0, 12));
        Assert.Equal(4, prot.Length);
        var protStr = AminoAcidHelper.ToString(prot);
        Assert.False(string.IsNullOrEmpty(protStr));

        var rc = NucleotideHelper.GetReverseComplement(r.Sequence);
        Assert.Equal(r.Length, rc.Length);
        Assert.Equal(NucleotideHelper.GetComplement(r.Sequence[0]), rc[^1]);
        Assert.Equal(NucleotideHelper.GetComplement(r.Sequence[^1]), rc[0]);

        var display = NucleotideHelper.ToString(r.Sequence.AsSpan(0, 60));
        Assert.True(display.All(c => c is 'A' or 'T' or 'C' or 'G'), $"Unexpected chars: {display}");
    }

    [Fact]
    public void Read_FivFasta_ParsesCorrectly()
    {
        var records = SequenceReader.Read(Path.Combine(GenomeDir, "FIV.fasta")).ToList();
        var r = Assert.Single(records);

        Assert.Contains("Feline immunodeficiency virus", r.Header);
        Assert.Equal(SequenceType.DNA, r.Type);
        Assert.True(r.Length > 9000, $"Expected >9000bp, got {r.Length}");

        var rc = NucleotideHelper.GetReverseComplement(r.Sequence);
        var doubleRc = NucleotideHelper.GetReverseComplement(rc);
        Assert.Equal(r.Sequence, doubleRc);
    }

    [Fact]
    public void Translation_HivStartCodons_ATG()
    {
        var records = SequenceReader.Read(Path.Combine(GenomeDir, "HIV.fasta")).ToList();
        var r = records[0];

        bool foundAtg = false;
        for (int i = 0; i < r.Length - 2; i++)
        {
            if (r.Sequence[i] == (byte)Nucleotide.A &&
                r.Sequence[i + 1] == (byte)Nucleotide.T &&
                r.Sequence[i + 2] == (byte)Nucleotide.G)
            {
                foundAtg = true;
                var aa = TranslationTable.TranslateCodon(r.Sequence.AsSpan(i, 3));
                Assert.Equal((byte)AminoAcid.Met, aa);
                break;
            }
        }
        Assert.True(foundAtg, "No ATG start codon found in HIV genome");
    }

    [Fact]
    public void NumericEncoding_GCBias_ReturnsCorrectValues()
    {
        var records = SequenceReader.Read(Path.Combine(GenomeDir, "HIV.fasta")).ToList();
        var r = records[0];
        var numeric = r.ToNumeric(NumericEncoding.GCBias);

        Assert.Equal(r.Length, numeric.Length);
        for (int i = 0; i < r.Length; i++)
        {
            bool isGc = r.Sequence[i] is 2 or 3;
            Assert.Equal(isGc ? 1.0 : 0.0, numeric[i]);
        }
    }

    [Fact]
    public void ReverseComplement_RoundTrip()
    {
        var records = SequenceReader.Read(Path.Combine(GenomeDir, "HIV.fasta")).ToList();
        var r = records[0];
        var rc = NucleotideHelper.GetReverseComplement(r.Sequence);
        var rc2 = NucleotideHelper.GetReverseComplement(rc);
        Assert.Equal<byte>(r.Sequence, rc2);
    }

    [Fact]
    public void Display_Hiv_RnaMode()
    {
        var records = SequenceReader.Read(Path.Combine(GenomeDir, "HIV.fasta")).ToList();
        var r = records[0];
        var dnaDisplay = NucleotideHelper.ToString(r.Sequence.AsSpan(0, 20), SequenceType.DNA);
        var rnaDisplay = NucleotideHelper.ToString(r.Sequence.AsSpan(0, 20), SequenceType.RNA);
        Assert.Contains("T", dnaDisplay);
        Assert.Contains("U", rnaDisplay);
        Assert.DoesNotContain("T", rnaDisplay);
    }
}
