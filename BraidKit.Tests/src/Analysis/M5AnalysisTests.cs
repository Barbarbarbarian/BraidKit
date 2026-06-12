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

    // ── PositionGrammarAnalyzer ──

    [Fact]
    public void PositionGrammar_MultiSeq_ReturnsPositionSpecificKmers()
    {
        var multiFasta = Path.Combine(_tmpDir, "multi.fasta");
        File.WriteAllText(multiFasta,
            ">seq1\nATGCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCG\n" +
            ">seq2\nATGCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCG\n" +
            ">seq3\nATGCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCGATCG\n");

        var result = PositionGrammarAnalyzer.Analyze(multiFasta, kmerSize: 4, bins: 5, topN: 5);
        Assert.Contains("Position Grammar", result);
        Assert.Contains("Sequences: 3", result);
        Assert.Contains("position-specific", result);
    }

    [Fact]
    public void PositionGrammar_SingleSeq_ReturnsError()
    {
        var result = PositionGrammarAnalyzer.Analyze(Path.Combine(_tmpDir, "dna.fasta"));
        Assert.Contains("At least 2 sequences", result);
    }

    // ── DotPlotAnalyzer ──

    [Fact]
    public void DotPlot_SelfComparison_ReturnsPlot()
    {
        var result = DotPlotAnalyzer.Analyze(
            Path.Combine(_tmpDir, "dna.fasta"), fileB: null,
            windowSize: 10, stepSize: 5, format: "ascii");
        Assert.Contains("Dot Plot", result);
        Assert.Contains("test_dna", result);
    }

    [Fact]
    public void DotPlot_TwoFiles_ReturnsPlot()
    {
        File.WriteAllText(Path.Combine(_tmpDir, "dna2.fasta"),
            ">test2\nATGCGATCGATCGATCGATCGATCG\n");
        var result = DotPlotAnalyzer.Analyze(
            Path.Combine(_tmpDir, "dna.fasta"),
            Path.Combine(_tmpDir, "dna2.fasta"),
            windowSize: 5, stepSize: 2, format: "data");
        Assert.Contains("Similarity", result);
        Assert.Contains("PosA", result);
    }
}
