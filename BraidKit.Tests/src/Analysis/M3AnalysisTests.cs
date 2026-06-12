using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class M3AnalysisTests : IDisposable
{
    private readonly string _tmpDir;

    public M3AnalysisTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);

        File.WriteAllText(Path.Combine(_tmpDir, "seq_a.fasta"),
            ">seq_a\nATGCGATCGATCGATCGATCGATCGATCGATCG\n");
        File.WriteAllText(Path.Combine(_tmpDir, "seq_b.fasta"),
            ">seq_b\nATGCGATCGATCGATCGATCGATCGATCGATCA\n");
        File.WriteAllText(Path.Combine(_tmpDir, "repeat.fasta"),
            ">repeat ATAT repeat test\nATATATATATATATATATATATATATATATAT\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    // ── RepeatsAnalyzer ──

    [Fact]
    public void Repeats_WithRepeatPattern_FindsRepeats()
    {
        var result = RepeatsAnalyzer.Analyze(Path.Combine(_tmpDir, "repeat.fasta"), minLength: 4, topN: 5);
        Assert.Contains("ATAT", result);
    }

    [Fact]
    public void Repeats_NoRepeatsBelowMinLength_ReturnsNoSignificant()
    {
        var result = RepeatsAnalyzer.Analyze(Path.Combine(_tmpDir, "seq_a.fasta"), minLength: 100, topN: 5);
        Assert.Contains("No significant repeats", result);
    }

    // ── PmiAnalyzer ──

    [Fact]
    public void Pmi_SingleScale_ReturnsTopPairs()
    {
        var result = PmiAnalyzer.Analyze(Path.Combine(_tmpDir, "seq_a.fasta"), windowSize: 5, mode: "single", topN: 5);
        Assert.Contains("Top positive", result);
        Assert.Contains("Top negative", result);
        Assert.Contains("Vocabulary size", result);
    }

    [Fact]
    public void Pmi_MultiScale_ReturnsStability()
    {
        var result = PmiAnalyzer.Analyze(Path.Combine(_tmpDir, "seq_a.fasta"), windowSize: 5, mode: "multi", topN: 5);
        Assert.Contains("Multi-scale", result);
        Assert.Contains("Stability", result);
    }
}
