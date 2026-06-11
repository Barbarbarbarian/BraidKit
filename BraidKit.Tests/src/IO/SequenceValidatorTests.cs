using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.IO;

public class SequenceValidatorTests
{
    [Fact]
    public void InferType_DnaOnly_ReturnsDNA()
    {
        Assert.Equal(SequenceType.DNA, SequenceValidator.InferType("ATGCATGC".AsSpan()));
    }

    [Fact]
    public void InferType_WithU_ReturnsRNA()
    {
        Assert.Equal(SequenceType.RNA, SequenceValidator.InferType("AUGCAUGC".AsSpan()));
    }

    [Fact]
    public void InferType_Protein_ReturnsProtein()
    {
        Assert.Equal(SequenceType.Protein, SequenceValidator.InferType("ACDEFGHIK".AsSpan()));
    }

    [Fact]
    public void InferType_MixedTU_PrefersDNA()
    {
        Assert.Equal(SequenceType.DNA, SequenceValidator.InferType("ATGCAUGC".AsSpan()));
    }
}
