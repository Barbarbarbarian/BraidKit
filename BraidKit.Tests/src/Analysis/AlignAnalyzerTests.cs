using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Integration tests for <see cref="AlignAnalyzer"/>: matrix resolution (auto/dna/blosum62),
/// BLAST-style markdown output with 1-based coordinates, and the canonical-stats gate
/// (bit score / E value only for BLOSUM62 + gap 11+1).
/// </summary>
public class AlignAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public AlignAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_align_{Guid.NewGuid():N}");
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
    public void Protein_pair_produces_blast_style_markdown_with_canonical_stats()
    {
        // Best local: AWGHEE vs AWHEAE (no gaps) = 4 + 11 - 2 + 0 - 1 + 5 = 17,
        // edging out the gapped AWGHE/AW-HE = 16.
        var pathA = WriteFasta("a.fasta", "GAWGHEE");
        var pathB = WriteFasta("b.fasta", "PAWHEAE");

        var output = AlignAnalyzer.Analyze(pathA, pathB);

        Assert.Contains("Smith-Waterman local alignment", output);
        Assert.Contains("BLOSUM62", output);
        Assert.Contains("gap 11+1", output);
        Assert.Contains("Score: 17", output);
        Assert.Contains("bits", output);        // canonical combo → bit score reported
        Assert.Contains("E ", output);          // ...and E value
        Assert.Contains("Identities = 3/6 (50.0%)", output);
        Assert.Contains("Gaps = 0/6", output);
        Assert.Contains("A range: 2 - 7", output);
        Assert.Contains("B range: 2 - 7", output);
        Assert.Contains("Query", output);
        Assert.Contains("Sbjct", output);
    }

    [Fact]
    public void Dna_input_resolves_dna_matrix()
    {
        var pathA = WriteFasta("a.fasta", "ACGTACGTAC");
        var pathB = WriteFasta("b.fasta", "ACGTTCGTAC"); // one substitution

        var output = AlignAnalyzer.Analyze(pathA, pathB);

        Assert.Contains("DNA (+5/-4)", output);
        Assert.DoesNotContain("BLOSUM62", output);
        Assert.DoesNotContain("bits", output); // non-canonical combo → no bit score
        Assert.Contains("Identities = 9/10 (90.0%)", output);
    }

    [Fact]
    public void Explicit_matrix_override_beats_auto_detection()
    {
        var pathA = WriteFasta("a.fasta", "ACGTACGTAC");
        var pathB = WriteFasta("b.fasta", "ACGTTCGTAC");

        var output = AlignAnalyzer.Analyze(pathA, pathB, matrix: "blosum62");

        Assert.Contains("BLOSUM62", output);
    }

    [Fact]
    public void Self_comparison_reports_full_identity()
    {
        var pathA = WriteFasta("a.fasta", "MVLSPADKTNVKAAWGKVGAHAGEYGAEALER");

        var output = AlignAnalyzer.Analyze(pathA);

        Assert.Contains("Identities = 32/32 (100.0%)", output);
        Assert.Contains("Gaps = 0/32 (0.0%)", output);
    }

    [Fact]
    public void Divergent_sequences_report_no_positive_alignment()
    {
        var pathA = WriteFasta("a.fasta", "AAAAAAAA");
        var pathB = WriteFasta("b.fasta", "DEDEDEDE");

        var output = AlignAnalyzer.Analyze(pathA, pathB);

        Assert.Contains("No local alignment with positive score", output);
    }

    [Fact]
    public void Unknown_matrix_name_returns_error()
    {
        var pathA = WriteFasta("a.fasta", "AAAA");
        var pathB = WriteFasta("b.fasta", "AAAA");

        var output = AlignAnalyzer.Analyze(pathA, pathB, matrix: "pam250");

        Assert.Contains("Error", output);
        Assert.Contains("pam250", output);
    }

    [Fact]
    public void Missing_file_returns_error()
    {
        var output = AlignAnalyzer.Analyze(Path.Combine(_tmpDir, "nope.fasta"));
        Assert.Contains("Error", output);
    }
}
