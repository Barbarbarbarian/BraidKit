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
