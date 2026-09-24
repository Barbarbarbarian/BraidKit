using BraidKit.Core.IO;

namespace BraidKit.Tests.IO;

public class GenBankLocationTests
{
    [Theory]
    [InlineData("72855..75755", 72855, 75755, false)]
    [InlineData("<123..456", 123, 456, false)]
    [InlineData(">123..456", 123, 456, false)]
    [InlineData("complement(100..200)", 100, 200, true)]
    [InlineData("COMPLEMENT(100..200)", 100, 200, true)]
    [InlineData("42", 42, 42, false)]
    public void TryParse_handles_simple_ranges(string location, int start, int end, bool reverse)
    {
        Assert.True(GenBankLocationParser.TryParse(location, out var parsed));
        Assert.Equal(start, parsed.Start);
        Assert.Equal(end, parsed.End);
        Assert.Equal(reverse, parsed.ReverseStrand);
    }

    [Theory]
    [InlineData("join(1..10,20..30)")]
    [InlineData("complement(join(1..5))")]
    [InlineData("order(1..2,3..4)")]
    [InlineData("1..10..20")]
    [InlineData("1..")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_rejects_compound_or_malformed_locations(string? location)
    {
        Assert.False(GenBankLocationParser.TryParse(location, out _));
    }

    [Fact]
    public void TryParse_rejects_inverted_or_zero_ranges()
    {
        Assert.False(GenBankLocationParser.TryParse("100..50", out _));
        Assert.False(GenBankLocationParser.TryParse("0..50", out _));
    }
}
