using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Sequences;

public class AminoAcidTests
{
    [Fact]
    public void AminoAcidEnum_Values_AreCorrect()
    {
        Assert.Equal(0, (byte)AminoAcid.Ala);
        Assert.Equal(11, (byte)AminoAcid.Lys);
        Assert.Equal(12, (byte)AminoAcid.Met);
        Assert.Equal(20, (byte)AminoAcid.Stop);
        Assert.Equal(22, (byte)AminoAcid.Unknown);
    }

    [Fact]
    public void GetChar_ReturnsCorrectSymbol()
    {
        Assert.Equal('A', AminoAcidHelper.GetChar((byte)AminoAcid.Ala));
        Assert.Equal('R', AminoAcidHelper.GetChar((byte)AminoAcid.Arg));
        Assert.Equal('*', AminoAcidHelper.GetChar((byte)AminoAcid.Stop));
        Assert.Equal('-', AminoAcidHelper.GetChar((byte)AminoAcid.Gap));
        Assert.Equal('X', AminoAcidHelper.GetChar((byte)AminoAcid.Unknown));
    }

    [Fact]
    public void FromChar_UpperAndLowerCase_ReturnsSame()
    {
        Assert.Equal(AminoAcidHelper.FromChar('A'), AminoAcidHelper.FromChar('a'));
        Assert.Equal(AminoAcidHelper.FromChar('G'), AminoAcidHelper.FromChar('g'));
        Assert.Equal(AminoAcidHelper.FromChar('*'), AminoAcidHelper.FromChar('*'));
    }

    [Fact]
    public void Parse_ValidSequence_ReturnsCorrectBytes()
    {
        var result = AminoAcidHelper.Parse("ACDEF*");
        Assert.Equal(6, result.Length);
        Assert.Equal((byte)AminoAcid.Ala, result[0]);
        Assert.Equal((byte)AminoAcid.Cys, result[1]);
        Assert.Equal((byte)AminoAcid.Asp, result[2]);
        Assert.Equal((byte)AminoAcid.Glu, result[3]);
        Assert.Equal((byte)AminoAcid.Phe, result[4]);
        Assert.Equal((byte)AminoAcid.Stop, result[5]);
    }

    [Fact]
    public void ToString_RoundTrip_Works()
    {
        var parsed = AminoAcidHelper.Parse("ARNDCQEGHILKMFPSTWYV");
        var result = AminoAcidHelper.ToString(parsed);
        Assert.Equal("ARNDCQEGHILKMFPSTWYV", result);
    }

    [Fact]
    public void MolecularWeight_Alanine_ReturnsCorrect()
    {
        Assert.Equal(89.09, AminoAcidHelper.GetMolecularWeight((byte)AminoAcid.Ala));
    }
}
