using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class RepeatsAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public RepeatsAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_repeats_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    [Fact]
    public void TandemRepeat_IsFound()
    {
        // Smoke test guarding the dedup-key change (tuple (start,len) instead of a collision-prone
        // content hash): repeats must still be discovered and counted.
        var seq = string.Concat(Enumerable.Repeat("ATG", 40)); // 120 bp, strong tandem repeat
        var path = Path.Combine(_tmpDir, "r.fasta");
        File.WriteAllText(path, $">r\n{seq}\n");

        var report = RepeatsAnalyzer.Analyze(path, minLength: 3);
        Assert.DoesNotContain("No significant repeats", report);
    }
}
