using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Sequences;

public class NucleotideTests
{
    [Fact]
    public void NucleotideEnum_Values_AreCorrect()
    {
        Assert.Equal(0, (byte)Nucleotide.A);
        Assert.Equal(1, (byte)Nucleotide.T);
        Assert.Equal(2, (byte)Nucleotide.C);
        Assert.Equal(3, (byte)Nucleotide.G);
        Assert.Equal(4, (byte)Nucleotide.N);
        Assert.Equal(15, (byte)Nucleotide.Gap);
    }

    [Fact]
    public void ToChar_StandardNucleotides_ReturnsCorrectChar()
    {
        Assert.Equal('A', NucleotideHelper.GetChar((byte)Nucleotide.A));
        Assert.Equal('T', NucleotideHelper.GetChar((byte)Nucleotide.T));
        Assert.Equal('C', NucleotideHelper.GetChar((byte)Nucleotide.C));
        Assert.Equal('G', NucleotideHelper.GetChar((byte)Nucleotide.G));
        Assert.Equal('N', NucleotideHelper.GetChar((byte)Nucleotide.N));
        Assert.Equal('-', NucleotideHelper.GetChar((byte)Nucleotide.Gap));
    }

    [Fact]
    public void ToRnaChar_ReturnsCorrectChar()
    {
        Assert.Equal('A', NucleotideHelper.GetRnaChar((byte)Nucleotide.A));
        Assert.Equal('U', NucleotideHelper.GetRnaChar((byte)Nucleotide.T));
        Assert.Equal('C', NucleotideHelper.GetRnaChar((byte)Nucleotide.C));
        Assert.Equal('G', NucleotideHelper.GetRnaChar((byte)Nucleotide.G));
    }

    [Fact]
    public void FromChar_UpperAndLowerCase_ReturnsSameValue()
    {
        Assert.Equal(NucleotideHelper.FromChar('A'), NucleotideHelper.FromChar('a'));
        Assert.Equal(NucleotideHelper.FromChar('T'), NucleotideHelper.FromChar('t'));
        Assert.Equal(NucleotideHelper.FromChar('G'), NucleotideHelper.FromChar('g'));
        Assert.Equal(NucleotideHelper.FromChar('C'), NucleotideHelper.FromChar('c'));
    }

    [Fact]
    public void FromChar_InvalidChar_ReturnsMaxValue()
    {
        Assert.Equal(byte.MaxValue, NucleotideHelper.FromChar('Z'));
        Assert.Equal(byte.MaxValue, NucleotideHelper.FromChar('1'));
        Assert.Equal(byte.MaxValue, NucleotideHelper.FromChar('!'));
    }

    [Fact]
    public void Complement_StandardBases_ReturnsCorrect()
    {
        Assert.Equal((byte)Nucleotide.T, NucleotideHelper.GetComplement((byte)Nucleotide.A));
        Assert.Equal((byte)Nucleotide.A, NucleotideHelper.GetComplement((byte)Nucleotide.T));
        Assert.Equal((byte)Nucleotide.G, NucleotideHelper.GetComplement((byte)Nucleotide.C));
        Assert.Equal((byte)Nucleotide.C, NucleotideHelper.GetComplement((byte)Nucleotide.G));
    }

    [Fact]
    public void Complement_IupacBases_ReturnsCorrect()
    {
        Assert.Equal((byte)Nucleotide.Y, NucleotideHelper.GetComplement((byte)Nucleotide.R));
        Assert.Equal((byte)Nucleotide.R, NucleotideHelper.GetComplement((byte)Nucleotide.Y));
        Assert.Equal((byte)Nucleotide.V, NucleotideHelper.GetComplement((byte)Nucleotide.B));
        Assert.Equal((byte)Nucleotide.H, NucleotideHelper.GetComplement((byte)Nucleotide.D));
        Assert.Equal((byte)Nucleotide.D, NucleotideHelper.GetComplement((byte)Nucleotide.H));
        Assert.Equal((byte)Nucleotide.B, NucleotideHelper.GetComplement((byte)Nucleotide.V));
    }

    [Fact]
    public void ReverseComplement_EvenLength_WorksCorrectly()
    {
        // "ATGC" → complement: "TACG" → reverse: "GCAT"
        byte[] seq = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.G, (byte)Nucleotide.C];
        var result = NucleotideHelper.GetReverseComplement(seq);
        Assert.Equal((byte)Nucleotide.G, result[0]);
        Assert.Equal((byte)Nucleotide.C, result[1]);
        Assert.Equal((byte)Nucleotide.A, result[2]);
        Assert.Equal((byte)Nucleotide.T, result[3]);
    }

    [Fact]
    public void ReverseComplement_InPlace_WorksCorrectly()
    {
        byte[] seq = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.G, (byte)Nucleotide.C];
        NucleotideHelper.ReverseComplement(seq.AsSpan());
        Assert.Equal((byte)Nucleotide.G, seq[0]);
        Assert.Equal((byte)Nucleotide.C, seq[1]);
        Assert.Equal((byte)Nucleotide.A, seq[2]);
        Assert.Equal((byte)Nucleotide.T, seq[3]);
    }

    [Fact]
    public void ToString_DnaSequence_ReturnsCorrectString()
    {
        byte[] seq = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.G, (byte)Nucleotide.C];
        Assert.Equal("ATGC", NucleotideHelper.ToString(seq, SequenceType.DNA));
    }

    [Fact]
    public void ToString_RnaSequence_UsesU()
    {
        byte[] seq = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.G, (byte)Nucleotide.C];
        Assert.Equal("AUGC", NucleotideHelper.ToString(seq, SequenceType.RNA));
    }

    [Fact]
    public void Parse_ValidDnaString_ReturnsCorrectBytes()
    {
        var result = NucleotideHelper.Parse("ATGC");
        Assert.Equal(4, result.Length);
        Assert.Equal((byte)Nucleotide.A, result[0]);
        Assert.Equal((byte)Nucleotide.T, result[1]);
        Assert.Equal((byte)Nucleotide.G, result[2]);
        Assert.Equal((byte)Nucleotide.C, result[3]);
    }

    [Fact]
    public void Parse_InvalidChar_Throws()
    {
        Assert.Throws<ArgumentException>(() => NucleotideHelper.Parse("ATZGC"));
    }

    [Fact]
    public void FromChar_Gap_ReturnsGapByte()
    {
        Assert.Equal((byte)Nucleotide.Gap, NucleotideHelper.FromChar('-'));
    }

    [Fact]
    public void Parse_GappedSequence_RoundTrips()
    {
        var bytes = NucleotideHelper.Parse("A-T");
        Assert.Equal((byte)Nucleotide.A, bytes[0]);
        Assert.Equal((byte)Nucleotide.Gap, bytes[1]);
        Assert.Equal((byte)Nucleotide.T, bytes[2]);
        Assert.Equal("A-T", NucleotideHelper.ToString(bytes, SequenceType.DNA));
    }

    [Fact]
    public void ComplementEncoding_ComplementPairsShareValue()
    {
        // Design intent (Docs/plan.md): A<->T = +1, C<->G = -1. Previously T and G were
        // flipped, yielding purine/pyrimidine instead of complement-pair encoding.
        byte[] atcg = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.C, (byte)Nucleotide.G];
        var enc = NumericEncoder.Encode(atcg, SequenceType.DNA, NumericEncoding.Complement);
        Assert.Equal(1.0, enc[0]);   // A
        Assert.Equal(1.0, enc[1]);   // T  (A <-> T complement pair)
        Assert.Equal(-1.0, enc[2]);  // C
        Assert.Equal(-1.0, enc[3]);  // G  (C <-> G complement pair)
    }

    [Fact]
    public void ComputeGc_ExcludesAmbiguousBases()
    {
        // G G N N A → 2 G/C, 1 A/T, 3 unambiguous (N excluded from counts and denominator).
        var (gc, at, n) = NucleotideHelper.ComputeGc(NucleotideHelper.Parse("GGNNA"));
        Assert.Equal(2, gc);
        Assert.Equal(1, at);
        Assert.Equal(3, n);
    }
}
