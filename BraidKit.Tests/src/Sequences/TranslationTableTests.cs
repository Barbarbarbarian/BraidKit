using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Sequences;

public class TranslationTableTests
{
    [Fact]
    public void Translate_ATG_ReturnsMet()
    {
        byte[] codon = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.G];
        Assert.Equal((byte)AminoAcid.Met, TranslationTable.TranslateCodon(codon));
    }

    [Fact]
    public void Translate_TAA_ReturnsStop()
    {
        byte[] codon = [(byte)Nucleotide.T, (byte)Nucleotide.A, (byte)Nucleotide.A];
        Assert.Equal((byte)AminoAcid.Stop, TranslationTable.TranslateCodon(codon));
    }

    [Fact]
    public void Translate_TTT_ReturnsPhe()
    {
        byte[] codon = [(byte)Nucleotide.T, (byte)Nucleotide.T, (byte)Nucleotide.T];
        Assert.Equal((byte)AminoAcid.Phe, TranslationTable.TranslateCodon(codon));
    }

    [Fact]
    public void Translate_FullSequence_ReturnsCorrectProtein()
    {
        // ATG GCT TAA → Met-Ala-Stop
        byte[] dna = NucleotideHelper.Parse("ATGGCTTAA");
        var protein = TranslationTable.Translate(dna);
        Assert.Equal(3, protein.Length);
        Assert.Equal((byte)AminoAcid.Met, protein[0]);
        Assert.Equal((byte)AminoAcid.Ala, protein[1]);
        Assert.Equal((byte)AminoAcid.Stop, protein[2]);
    }

    [Fact]
    public void Translate_RnaCodon_AUG_ReturnsMet()
    {
        byte[] codon = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.G];
        Assert.Equal((byte)AminoAcid.Met, TranslationTable.TranslateCodon(codon));
    }

    [Fact]
    public void TranslateCodon_ShortSpan_ReturnsUnknown()
    {
        // A partial codon (span < 3) must not throw; it resolves to Unknown, consistent with
        // how the Standard table maps invalid/ambiguous codons.
        Assert.Equal((byte)AminoAcid.Unknown, TranslationTable.TranslateCodon([]));
        Assert.Equal((byte)AminoAcid.Unknown, TranslationTable.TranslateCodon([(byte)Nucleotide.A]));
        Assert.Equal((byte)AminoAcid.Unknown, TranslationTable.TranslateCodon([(byte)Nucleotide.A, (byte)Nucleotide.T]));
    }
}
