using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Tests for <see cref="SearchAnalyzer"/>'s mismatch tolerance (BK-12): "≤K mismatches at
/// constrained positions" layered on top of IUPAC wildcards. The motivating pattern was the
/// Spyradenecus array unit <c>TCAAA-N9-TTTGA</c> searched at ≤1 mismatch (#177).
/// </summary>
public class SearchAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public SearchAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_search_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    private string WriteFasta(string seq)
    {
        var path = Path.Combine(_tmpDir, "s.fasta");
        File.WriteAllText(path, $">s\n{seq}\n");
        return path;
    }

    private static string Noise(int length, uint seed)
    {
        var chars = new char[length];
        var bases = "ACGT";
        uint state = seed;
        state ^= state << 13; state ^= state >> 17; state ^= state << 5;
        for (var i = 0; i < length; i++)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            chars[i] = bases[(int)(state >> 30) & 3];
        }
        return new string(chars);
    }

    [Fact]
    public void Mismatch_FindsPatternsWithKMutations()
    {
        // The #177 unit, one mutation in a constrained position: invisible at 0 mismatches,
        // found at 1.
        var unit = "TCAAA" + "ACGTTAGCA" + "TTTGA";
        var mutated = "TCAAA" + "ACGTTAGCA" + "TTTCA"; // last constrained position G→C
        var path = WriteFasta(Noise(100, 7) + mutated + Noise(100, 8));

        Assert.Contains("No matches found", SearchAnalyzer.Analyze(path, unit));
        var fuzzy = SearchAnalyzer.Analyze(path, unit, mismatch: 1);
        Assert.DoesNotContain("No matches found", fuzzy);
        Assert.Contains("Max mismatches: 1", fuzzy);
    }

    [Fact]
    public void Mismatch_BudgetIsRespected()
    {
        var pattern = "ACGTACGTAC";
        var twoMuts = "ACGTACCTTC"; // positions 7 and 9 differ
        var path = WriteFasta(Noise(50, 9) + twoMuts + Noise(50, 10));

        Assert.Contains("No matches found", SearchAnalyzer.Analyze(path, pattern, mismatch: 1));
        Assert.DoesNotContain("No matches found", SearchAnalyzer.Analyze(path, pattern, mismatch: 2));
    }

    [Fact]
    public void WildcardPositions_NeverCountAsMismatch()
    {
        // N positions accept any base — they must not eat the mismatch budget. With the wildcard
        // absorbing an arbitrary base, 0 mismatches still match.
        var pattern = "TCAAA-NNNNNNNNN-TTTGA".Replace("-", "");
        var seq = "TCAAA" + "TTTTTTTTA" + "TTTGA";
        var path = WriteFasta(seq);

        var exact = SearchAnalyzer.Analyze(path, pattern, mismatch: 0);
        Assert.DoesNotContain("No matches found", exact);
    }

    [Fact]
    public void Mismatch_WorksOnReverseComplement()
    {
        var unit = "TCAAAACGTTAGCATTTGA";
        var rc = new string(unit.Reverse().Select(c => c switch
        { 'A' => 'T', 'T' => 'A', 'C' => 'G', 'G' => 'C', _ => c }).ToArray());
        var rcOneMut = rc[..5] + (rc[5] == 'A' ? 'C' : 'A') + rc[6..]; // one constrained mutation
        var path = WriteFasta(Noise(60, 11) + rcOneMut + Noise(60, 12));

        Assert.Contains("No matches found", SearchAnalyzer.Analyze(path, unit, includeReverse: true));
        var fuzzy = SearchAnalyzer.Analyze(path, unit, includeReverse: true, mismatch: 1);
        // The + strand legitimately has no match (the mutation is on the reverse-complement
        // copy); the rev-comp section must find it: "(1 hits on + strand)".
        Assert.Contains("(1 hits on + strand)", fuzzy);
    }

    [Fact]
    public void Mismatch_Negative_IsRejected()
        => Assert.StartsWith("Error:", SearchAnalyzer.Analyze(WriteFasta("ACGT"), "ACG", mismatch: -1));

    [Fact]
    public void Mismatch_WithTranslate_IsRejected()
        => Assert.StartsWith("Error:", SearchAnalyzer.Analyze(WriteFasta("ACGTACGTAC"), "MK", translate: true, mismatch: 1));
}
