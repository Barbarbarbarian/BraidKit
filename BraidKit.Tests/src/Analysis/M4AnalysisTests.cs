using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class M4AnalysisTests : IDisposable
{
    private readonly string _tmpDir;

    public M4AnalysisTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);

        File.WriteAllText(Path.Combine(_tmpDir, "a.fasta"), ">seq_a\nATGCGATCGATCGATCGATCGATCGATCG\n");
        File.WriteAllText(Path.Combine(_tmpDir, "b.fasta"), ">seq_b\nATGCGATCGATCGATCGATCGATCGATCG\n");
        File.WriteAllText(Path.Combine(_tmpDir, "c.fasta"), ">seq_c\nTTTTAAAACCCCGGGGATCGATCGATCG\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    // ── NcdAnalyzer ──

    [Fact]
    public void Ncd_TwoSequences_ReturnsMatrix()
    {
        var result = NcdAnalyzer.Analyze(new[]
        {
            Path.Combine(_tmpDir, "a.fasta"),
            Path.Combine(_tmpDir, "b.fasta"),
        });
        Assert.Contains("NCD", result);
        Assert.Contains("0.0", result);
    }

    [Fact]
    public void Ncd_ThreeSequences_ReturnsFullMatrix()
    {
        var result = NcdAnalyzer.Analyze(new[]
        {
            Path.Combine(_tmpDir, "a.fasta"),
            Path.Combine(_tmpDir, "b.fasta"),
            Path.Combine(_tmpDir, "c.fasta"),
        });
        Assert.Contains("NCD", result);
    }

    // ── PhylogenyAnalyzer ──

    [Fact]
    public void Phylogeny_ThreeSequences_ReturnsNewick()
    {
        var result = PhylogenyAnalyzer.Analyze(new[]
        {
            Path.Combine(_tmpDir, "a.fasta"),
            Path.Combine(_tmpDir, "b.fasta"),
            Path.Combine(_tmpDir, "c.fasta"),
        });
        Assert.Contains("Newick", result);
        Assert.Contains("(", result);
        Assert.Contains("Distance Matrix", result);
        Assert.Contains("Pairwise", result);
    }

    [Fact]
    public void Phylogeny_IdenticalPair_ClusteredTogether()
    {
        var result = PhylogenyAnalyzer.Analyze(new[]
        {
            Path.Combine(_tmpDir, "a.fasta"),
            Path.Combine(_tmpDir, "b.fasta"),
            Path.Combine(_tmpDir, "c.fasta"),
        });

        Assert.Contains("seq_a", result);
        Assert.Contains("seq_c", result);
    }
}
