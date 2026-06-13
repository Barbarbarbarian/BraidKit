using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class ReportAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public ReportAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_rep_{Guid.NewGuid():N}");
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

    [Fact]
    public void Entropy_UniformDna_HitsMaxNormalized()
    {
        // Equal A/C/G/T composition -> entropy = log2(4) -> normalized 100.0%.
        // (Previously DNA used the 2-state GCBias signal normalized by log2(4), capping at 50%.)
        var report = ReportAnalyzer.Analyze(WriteFasta(string.Concat(Enumerable.Repeat("ACGT", 50))));
        Assert.Contains("(100.0%)", report);
    }

    [Fact]
    public void Entropy_Homopolymer_IsZero()
    {
        var report = ReportAnalyzer.Analyze(WriteFasta(string.Concat(Enumerable.Repeat("AAAA", 50))));
        Assert.Contains("(0.0%)", report);
    }
}
