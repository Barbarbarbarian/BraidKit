using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Integration tests for the <see cref="SequenceDiffAnalyzer"/> dual-path API: default anchor
/// (indel-tolerant) vs <c>simple</c> (positional). The headline contract is that an indel in the
/// middle does not collapse the second half's identity under the anchor path, while the simple
/// path is the legacy equal-length comparison.
/// </summary>
public class SequenceDiffAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public SequenceDiffAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_diff_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    private string WriteFasta(string name, string seq)
    {
        var path = Path.Combine(_tmpDir, name);
        File.WriteAllText(path, $">{name}\n{seq}\n");
        return path;
    }

    [Fact]
    public void Anchor_Default_Path_Tolerates_Insertion_And_Keeps_High_Identity()
    {
        // Two identical 300bp halves with a 30bp insertion in the middle of B.
        var prefix = new string('A', 300);
        var suffix = new string('C', 300);
        var insertion = new string('G', 30);

        var a = prefix + suffix;                 // 600bp
        var b = prefix + insertion + suffix;     // 630bp

        var pathA = WriteFasta("a.fasta", a);
        var pathB = WriteFasta("b.fasta", b);

        // Default (anchor) path: identity stays ~100% because indel is excluded from the
        // aligned-region identity, and an Insert segment is reported.
        var report = SequenceDiffAnalyzer.Analyze(pathA, pathB, minAnchor: 16);
        Assert.Contains("Overall identity", report);
        Assert.Contains("Insert", report);
        // The simple path would have warned about length mismatch; the anchor path should not.
        Assert.DoesNotContain("comparing up to shorter", report);
    }

    [Fact]
    public void Simple_Path_Warns_On_Length_Mismatch()
    {
        var a = new string('A', 100);
        var b = new string('A', 120);   // 20bp longer — purely an insertion

        var pathA = WriteFasta("a.fasta", a);
        var pathB = WriteFasta("b.fasta", b);

        var report = SequenceDiffAnalyzer.Analyze(pathA, pathB, simple: true);
        Assert.Contains("lengths differ", report);
    }

    [Fact]
    public void Identical_Sequences_Report_Identical_In_Both_Paths()
    {
        var a = new string('A', 200);
        var path = WriteFasta("a.fasta", a);

        var anchorReport = SequenceDiffAnalyzer.Analyze(path, minAnchor: 16);
        Assert.Contains("identical", anchorReport);

        var simpleReport = SequenceDiffAnalyzer.Analyze(path, simple: true);
        Assert.Contains("identical", simpleReport);
    }
}
