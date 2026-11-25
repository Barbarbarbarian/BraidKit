using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class M2AnalysisTests : IDisposable
{
    private readonly string _tmpDir;

    public M2AnalysisTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);

        File.WriteAllText(Path.Combine(_tmpDir, "dna.fasta"),
            ">test_dna ATGC test\nATGCGATCGATCGATCGATCGATCGATCG\n");
        File.WriteAllText(Path.Combine(_tmpDir, "protein.fasta"),
            ">test_prot\nMVLSPADKTNVKAAWGKVGAHAGEYGAEALERMFLSFPTTKTYFPHFDLSH\n");
        File.WriteAllText(Path.Combine(_tmpDir, "ambiguous.fasta"),
            ">amb 10 of 26 N\nACGTACGTACGTACGTNNNNNNNNNN\n");
        File.WriteAllText(Path.Combine(_tmpDir, "homopolymer.fasta"),
            ">hp\nAAAAAAAAAANNNNNNNNNN\n");
        File.WriteAllText(Path.Combine(_tmpDir, "amb4.fasta"),
            ">amb4 4% N\n" + string.Concat(Enumerable.Repeat("ACGT", 24)) + "NNNN\n");
        File.WriteAllText(Path.Combine(_tmpDir, "amb8.fasta"),
            ">amb8 8% N\n" + string.Concat(Enumerable.Repeat("ACGT", 23)) + "NNNNNNNN\n");
        File.WriteAllText(Path.Combine(_tmpDir, "allambiguous.fasta"),
            ">all_n\n" + new string('N', 20) + "\n");
        File.WriteAllText(Path.Combine(_tmpDir, "multi.fasta"),
            ">rec1\nACGTACGTAC\n>rec2\nACGTTTGGCCAA\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    // ── KmerAnalyzer ──

    [Fact]
    public void Kmer_Dna_ReturnsResults()
    {
        var result = KmerAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), maxN: 3);
        Assert.Contains("Entropy", result);
        Assert.Contains("Zipf", result);
        Assert.Contains("Conditional Entropy Curve", result);
    }

    [Fact]
    public void Kmer_Aggregate_PoolsRecords()
    {
        var result = KmerAnalyzer.Analyze(Path.Combine(_tmpDir, "multi.fasta"), maxN: 3, aggregate: true);
        Assert.Contains("pooled: 2 records", result);
        Assert.Contains("junction k-mers", result);
    }

    [Fact]
    public void Kmer_ShuffleControl_AddsSectionAndSparseWarning()
    {
        // 26 bp vs 4^3=64 cells → 26 < 50×64，稀疏警告必须触发（BK-2 小样本偏差提示）
        var result = KmerAnalyzer.Analyze(Path.Combine(_tmpDir, "ambiguous.fasta"), maxN: 3, shuffleControl: true);
        Assert.Contains("Shuffle Control", result);
        Assert.Contains("S_k", result);
        Assert.Contains("⚠ small-sample", result);
    }

    // ── EntropyAnalyzer ──

    [Fact]
    public void Entropy_Dna_SlidingWindow_ReturnsProfile()
    {
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), 10, 5, "gc");
        Assert.Contains("Normalized", result);
        Assert.Contains("window", result.ToLowerInvariant());
    }

    [Fact]
    public void Entropy_RawEncoding_ReturnsProfile()
    {
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), 10, 5, "raw");
        Assert.Contains("Normalized", result);
        Assert.Contains("window", result.ToLowerInvariant());
    }

    [Fact]
    public void Entropy_AutoWindowSize_Works()
    {
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), 0, 0, "raw");
        Assert.Contains("Normalized", result);
        Assert.Contains("Sliding Window", result);
    }

    // ── EntropyAnalyzer ambiguity handling ──

    [Fact]
    public void Entropy_NoAmbiguousCodes_NoFactLine()
    {
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"));
        Assert.DoesNotContain("Ambiguous codes:", result);
    }

    [Fact]
    public void Entropy_AmbiguousExcluded_HOverUnambiguousOnly()
    {
        // 16 unambiguous (ACGT x4) + 10 N: filtered overall H = log2(4) = 2.0 exactly.
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "ambiguous.fasta"));
        Assert.Contains("excluded from overall entropy", result);
        Assert.Contains("2.0000 bits/symbol", result);
    }

    [Fact]
    public void Entropy_AmbiguousIncluded_OptInChangesOverall()
    {
        // 10 A + 10 N: filtered → single symbol, H = 0; included → p=0.5 each, H = 1.0.
        var excluded = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "homopolymer.fasta"));
        var included = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "homopolymer.fasta"), includeAmbiguous: true);
        Assert.Contains("0.0000 bits/symbol", excluded);
        Assert.Contains("1.0000 bits/symbol", included);
        Assert.Contains("included in overall entropy", included);
    }

    [Fact]
    public void Entropy_AmbiguousWarningBoundary()
    {
        // 4% ambiguous → no warning; 8% → ⚠ fires.
        var below = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "amb4.fasta"));
        var above = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "amb8.fasta"));
        Assert.Contains("Ambiguous codes:", below);
        Assert.DoesNotContain("⚠", below);
        Assert.Contains("⚠", above);
    }

    [Fact]
    public void Entropy_GcEncoding_AmbiguousNoEffectLine()
    {
        // gc encoding: ambiguity is already folded to 0 — fact line states no effect, no filtering.
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "ambiguous.fasta"), 0, 0, "gc");
        Assert.Contains("no effect on GC binary signal", result);
    }

    [Fact]
    public void Entropy_AllAmbiguous_OverallEntropyZeroWithoutCrash()
    {
        // All-N record: filtered set empty → H = 0, no crash/NaN.
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "allambiguous.fasta"));
        Assert.Contains("0.0000 bits/symbol", result);
        Assert.Contains("excluded from overall entropy", result);
    }

    [Fact]
    public void Entropy_ProteinRecord_NoAmbiguousFactLine()
    {
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "protein.fasta"));
        Assert.DoesNotContain("Ambiguous codes:", result);
    }

    [Fact]
    public void Entropy_UnknownType_LabelHintsInference()
    {
        // 无 T/U 的 poly-A+N 序列判 Unknown —— label 必须提示推断不确定（BK-4）
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "homopolymer.fasta"));
        Assert.Contains("inferred as Unknown", result);
    }

    [Fact]
    public void Entropy_Summary_OneLinePerRecord_WithSummaryBlock()
    {
        var result = EntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "multi.fasta"), summary: true);
        Assert.Contains("Summary (2 records", result);
        Assert.Contains("rec1", result);
        Assert.Contains("rec2", result);
        Assert.DoesNotContain("Sliding Window", result);
    }


    // ── AutocorrAnalyzer ──

    [Fact]
    public void Autocorr_Dna_ReturnsLagValues()
    {
        var result = AutocorrAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), 10, "gc");
        Assert.Contains("Lag", result);
        Assert.Contains("GC", result);
    }

    [Fact]
    public void Autocorr_Protein_ReturnsResults()
    {
        var result = AutocorrAnalyzer.Analyze(Path.Combine(_tmpDir, "protein.fasta"), 10, "raw");
        Assert.Contains("Lag", result);
    }

    // ── RunLengthAnalyzer ──

    [Fact]
    public void RunLength_Dna_ReturnsProfile()
    {
        var result = RunLengthAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"));
        Assert.Contains("Total runs", result);
        Assert.Contains("Average run", result);
        Assert.Contains("Max run", result);
    }
}
