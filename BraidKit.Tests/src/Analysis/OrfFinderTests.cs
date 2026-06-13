using BraidKit.Core.Analysis;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Analysis;

public class OrfFinderTests
{
    private static readonly string FwdOrf = "ATG" + string.Concat(Enumerable.Repeat("GCA", 40)) + "TAA"; // 126 bp

    [Fact]
    public void ForwardStrand_Orf_HasGenomeCoordsAndMetStart()
    {
        var orfs = OrfFinder.FindAll(NucleotideHelper.Parse(FwdOrf), new OrfOptions(MinLengthBp: 100));
        var orf = Assert.Single(orfs, o => o.Strand == '+');
        Assert.Equal(1, orf.Start);
        Assert.Equal(126, orf.End);
        Assert.Equal(126, orf.LengthBp);
        Assert.Equal(1, orf.Frame);
        Assert.True(orf.HasStop);
        Assert.Equal((byte)AminoAcid.Met, orf.Protein[0]);
    }

    [Fact]
    public void ReverseStrand_Orf_FoundOnMinusStrand()
    {
        // The reverse complement of a forward ORF: the gene now lies on the minus strand.
        var rcBytes = NucleotideHelper.GetReverseComplement(NucleotideHelper.Parse(FwdOrf));
        var orfs = OrfFinder.FindAll(rcBytes, new OrfOptions(MinLengthBp: 100));
        var orf = Assert.Single(orfs, o => o.Strand == '-');
        Assert.True(orf.Start < orf.End, $"reverse ORF must have Start ({orf.Start}) <= End ({orf.End})");
        Assert.Equal(126, orf.LengthBp);
        Assert.True(orf.HasStop);
        Assert.Equal((byte)AminoAcid.Met, orf.Protein[0]);
    }

    [Fact]
    public void RequireStop_ExcludesTrailingOrfs()
    {
        var stopless = "ATG" + string.Concat(Enumerable.Repeat("GCA", 100)); // 303 bp, no stop
        var bytes = NucleotideHelper.Parse(stopless);

        Assert.Empty(OrfFinder.FindAll(bytes, new OrfOptions(MinLengthBp: 300, RequireStop: true)));

        var loose = OrfFinder.FindAll(bytes, new OrfOptions(MinLengthBp: 300, RequireStop: false));
        var orf = Assert.Single(loose);
        Assert.False(orf.HasStop);
    }

    [Fact]
    public void MinLength_FiltersShortOrfs()
    {
        var shortOrf = "ATG" + string.Concat(Enumerable.Repeat("GCA", 30)) + "TAA"; // 96 bp
        Assert.Empty(OrfFinder.FindAll(NucleotideHelper.Parse(shortOrf), new OrfOptions(MinLengthBp: 100)));
    }

    [Fact]
    public void BothStrands_FindsForwardAndReverse()
    {
        // A self-reverse-complementary-ish setup: a forward ORF whose RC also appears, so both
        // strands yield an ORF.
        var seq = FwdOrf + NucleotideHelper.ToString(
            NucleotideHelper.GetReverseComplement(NucleotideHelper.Parse(FwdOrf)), SequenceType.DNA);
        var orfs = OrfFinder.FindAll(NucleotideHelper.Parse(seq), new OrfOptions(MinLengthBp: 100));
        Assert.Contains(orfs, o => o.Strand == '+');
        Assert.Contains(orfs, o => o.Strand == '-');
    }

    [Fact]
    public void GeneticCode_ChangesStopDetection()
    {
        // ATG GCA GCA GCA TGA GCA GCA GCA TAA : under Standard, TGA=Stop -> ORF ends at TGA (15bp).
        // Under Vertebrate Mitochondrial, TGA=Trp -> ORF runs on to TAA (27bp). The code must
        // affect BOTH stop detection (which ORF is found) and the translated protein.
        var seq = NucleotideHelper.Parse("ATGGCAGCAGCATGAGCAGCAGCATAA");

        var std = OrfFinder.FindAll(seq, new OrfOptions(MinLengthBp: 6, RequireStop: true,
            Strands: StrandSearch.Forward, GeneticCode: GeneticCode.Standard)).MaxBy(o => o.LengthBp)!;
        var mito = OrfFinder.FindAll(seq, new OrfOptions(MinLengthBp: 6, RequireStop: true,
            Strands: StrandSearch.Forward, GeneticCode: GeneticCode.VertebrateMitochondrial)).MaxBy(o => o.LengthBp)!;

        Assert.Equal(15, std.LengthBp);    // M A A A Stop
        Assert.Equal(27, mito.LengthBp);   // M A A A W A A A Stop
        Assert.Equal((byte)AminoAcid.Trp, mito.Protein[4]);   // the TGA, read as Trp under table 2
    }
}
