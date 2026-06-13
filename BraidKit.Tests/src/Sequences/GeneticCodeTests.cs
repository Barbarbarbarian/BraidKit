using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Sequences;

public class GeneticCodeTests
{
    private static byte[] Codon(string s) => NucleotideHelper.Parse(s);

    [Fact]
    public void Tga_IsStop_UnderStandard_ButTrp_UnderVertebrateMito()
    {
        var tga = Codon("TGA");
        Assert.Equal((byte)AminoAcid.Stop, TranslationTable.TranslateCodon(tga));
        Assert.Equal((byte)AminoAcid.Stop, TranslationTable.TranslateCodon(tga, GeneticCode.Standard));
        Assert.Equal((byte)AminoAcid.Trp, TranslationTable.TranslateCodon(tga, GeneticCode.VertebrateMitochondrial));
    }

    [Fact]
    public void VertebrateMito_ReassignsFourCodons()
    {
        var mito = GeneticCode.VertebrateMitochondrial;
        Assert.Equal((byte)AminoAcid.Ile, TranslationTable.TranslateCodon(Codon("ATA"), GeneticCode.Standard));
        Assert.Equal((byte)AminoAcid.Met, TranslationTable.TranslateCodon(Codon("ATA"), mito));
        Assert.Equal((byte)AminoAcid.Arg, TranslationTable.TranslateCodon(Codon("AGA"), GeneticCode.Standard));
        Assert.Equal((byte)AminoAcid.Stop, TranslationTable.TranslateCodon(Codon("AGA"), mito));
    }

    [Fact]
    public void FromNcbiTable_ResolvesTables()
    {
        Assert.Same(GeneticCode.Standard, GeneticCode.FromNcbiTable(1));
        Assert.Same(GeneticCode.VertebrateMitochondrial, GeneticCode.FromNcbiTable(2));
        Assert.Same(GeneticCode.Standard, GeneticCode.FromNcbiTable(999)); // unknown -> Standard
    }

    [Fact]
    public void Translate_FullSequence_UsesCode()
    {
        // "ATG TGA": Standard -> Met,Stop; Vertebrate Mito -> Met,Trp (no stop).
        var seq = NucleotideHelper.Parse("ATGTGA");
        Assert.Equal((byte)AminoAcid.Stop, TranslationTable.Translate(seq, GeneticCode.Standard)[1]);
        Assert.Equal((byte)AminoAcid.Trp, TranslationTable.Translate(seq, GeneticCode.VertebrateMitochondrial)[1]);
    }
}
