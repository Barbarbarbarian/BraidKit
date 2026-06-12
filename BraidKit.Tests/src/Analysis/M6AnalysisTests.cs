using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class M6AnalysisTests : IDisposable
{
    private readonly string _tmpDir;

    public M6AnalysisTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);

        File.WriteAllText(Path.Combine(_tmpDir, "dna.fasta"),
            ">test_dna\nATGAAATAGATGCCCTGAATGTTTTGA\n");
        File.WriteAllText(Path.Combine(_tmpDir, "protein.fasta"),
            ">test_prot\nMVLSPADKTNVKAAWGKVGA\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    // ── ComplementAnalyzer ──

    [Fact]
    public void Complement_Reverse_ReturnsReverseComplement()
    {
        var result = ComplementAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), reverse: true);
        Assert.Contains("Reverse Complement", result);
        Assert.Contains("TAC", result);
    }

    [Fact]
    public void Complement_ForwardOnly_ReturnsComplement()
    {
        var result = ComplementAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), reverse: false);
        Assert.Contains("Complement", result);
    }

    // ── TranslateAnalyzer ──

    [Fact]
    public void Translate_SingleFrame_ReturnsProtein()
    {
        var result = TranslateAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), frame: 0, allFrames: false);
        Assert.Contains("Frame +1", result);
        Assert.Contains("Met", result);
    }

    [Fact]
    public void Translate_AllFrames_ReturnsSixFrames()
    {
        var result = TranslateAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), frame: 0, allFrames: true);
        Assert.Contains("Frame +1", result);
        Assert.Contains("Frame +2", result);
        Assert.Contains("Frame +3", result);
        Assert.Contains("Frame -1", result);
        Assert.Contains("Frame -2", result);
        Assert.Contains("Frame -3", result);
    }

    // ── OrfAnalyzer ──

    [Fact]
    public void Orf_DnaSequence_FindsOrfs()
    {
        var result = OrfAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), minLength: 9);
        Assert.Contains("Total ORFs", result);
        Assert.Contains("Frame", result);
    }

    [Fact]
    public void Orf_HighMinLength_NoOrfs()
    {
        var result = OrfAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), minLength: 10000);
        Assert.Contains("No ORFs", result);
    }

    // ── CodonUsageAnalyzer ──

    [Fact]
    public void CodonUsage_Dna_ReturnsTable()
    {
        var result = CodonUsageAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), frame: 0);
        Assert.Contains("Codon Usage", result);
        Assert.Contains("RSCU", result);
        Assert.Contains("ATG", result);
    }

    // ── GcProfileAnalyzer ──

    [Fact]
    public void GcProfile_Dna_ReturnsProfile()
    {
        var result = GcProfileAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), windowSize: 10, step: 5);
        Assert.Contains("GC content", result);
        Assert.Contains("Sliding", result);
    }

    // ── SearchAnalyzer ──

    [Fact]
    public void Search_ExactMatch_FindsHits()
    {
        var result = SearchAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), "ATG", includeReverse: false);
        Assert.Contains("hits", result);
    }

    [Fact]
    public void Search_IupacN_FindsAnyBase()
    {
        var result = SearchAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), "ATN", includeReverse: false);
        Assert.Contains("hits", result);
    }

    [Fact]
    public void Search_NoMatch_ReturnsNoMatches()
    {
        var result = SearchAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), "GGGGGGG", includeReverse: false);
        Assert.Contains("0 hits", result);
    }

    // ── FingerprintAnalyzer ──

    [Fact]
    public void Fingerprint_Dna_ReturnsHashes()
    {
        var result = FingerprintAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"));
        Assert.Contains("MD5", result);
        Assert.Contains("SHA256", result);
        Assert.Contains("GC%", result);
    }

    [Fact]
    public void Fingerprint_SameSequence_SameHash()
    {
        File.WriteAllText(Path.Combine(_tmpDir, "dna2.fasta"), ">test_dna\nATGAAATAGATGCCCTGAATGTTTTGA\n");
        var r1 = FingerprintAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"));
        var r2 = FingerprintAnalyzer.Analyze(Path.Combine(_tmpDir, "dna2.fasta"));

        var hash1 = r1.Split('\n').First(l => l.Contains("MD5:"));
        var hash2 = r2.Split('\n').First(l => l.Contains("MD5:"));
        Assert.Equal(hash1, hash2);
    }
}
