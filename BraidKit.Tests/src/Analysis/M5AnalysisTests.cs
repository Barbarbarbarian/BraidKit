using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class M5AnalysisTests : IDisposable
{
    private readonly string _tmpDir;

    public M5AnalysisTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);

        File.WriteAllText(Path.Combine(_tmpDir, "dna.fasta"),
            ">test_dna\nATGCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCG\n");
        File.WriteAllText(Path.Combine(_tmpDir, "protein.fasta"),
            ">test_prot\nMVLSPADKTNVKAAWGKVGAHAGEYGAEALERMFLSFPTTKTYFPHFDLSH\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    // ── BpeAnalyzer ──

    [Fact]
    public void Bpe_Dna_ReturnsVocabulary()
    {
        var result = BpeAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), vocabSize: 16, topN: 5);
        Assert.Contains("Vocabulary", result);
        Assert.Contains("Token count", result);
    }

    // ── LzAnalyzer ──

    [Fact]
    public void Lz_Lz78_ReturnsDictionary()
    {
        var result = LzAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), mode: "lz78", topN: 5);
        Assert.Contains("LZ78", result);
        Assert.Contains("Dictionary size", result);
        Assert.Contains("Compress ratio", result);
    }

    [Fact]
    public void Lz_Lz77_ReturnsTokens()
    {
        var result = LzAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), mode: "lz77", topN: 5);
        Assert.Contains("LZ77", result);
        Assert.Contains("Total tokens", result);
    }

    // ── WaveletAnalyzer ──

    [Fact]
    public void Wavelet_Dna_ReturnsDecomposition()
    {
        var result = WaveletAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), levels: 2, wavelet: "haar", encoding: "gc");
        Assert.Contains("Levels", result);
        Assert.Contains("Approx", result);
        Assert.Contains("Detail", result);
    }

    // ── CepstrumAnalyzer ──

    [Fact]
    public void Cepstrum_Dna_ReturnsAnalysis()
    {
        var result = CepstrumAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), encoding: "gc", threshold: 2.0);
        Assert.Contains("Cepstrum", result);
    }

    // ── IocAnalyzer ──

    [Fact]
    public void Ioc_Dna_ReturnsIndex()
    {
        var result = IocAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"));
        Assert.Contains("Index of Coincidence", result);
        Assert.Contains("IC:", result);
        Assert.Contains("Random IC", result);
    }

    // ── PermEntropyAnalyzer ──

    [Fact]
    public void PermEntropy_Dna_ReturnsEntropy()
    {
        var result = PermEntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), maxOrder: 5);
        Assert.Contains("Permutation Entropy", result);
        Assert.Contains("Order", result);
    }

    // ── SpectralEntropyAnalyzer ──

    [Fact]
    public void SpectralEntropy_Dna_ReturnsEntropy()
    {
        var result = SpectralEntropyAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"), encoding: "gc");
        Assert.Contains("Spectral Entropy", result);
        Assert.Contains("beta", result);
    }
}
