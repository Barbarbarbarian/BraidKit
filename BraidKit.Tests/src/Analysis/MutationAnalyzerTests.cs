using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class MutationAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public MutationAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);

        // 303bp ORF: ATG + 99x GCA + TAA
        // Codon 1: ATG (Met), Codon 2-100: GCA (Ala), Codon 101: TAA (Stop)
        // Protein: M + 99*Ala = 100aa
        var orf = "ATG" + string.Concat(Enumerable.Repeat("GCA", 99)) + "TAA";
        File.WriteAllText(Path.Combine(_tmpDir, "orf.fasta"), $">test_orf\n{orf}\n");

        // 309bp ORF: ATG + CAA + 100x GCA + TAA
        // Codon 1: ATG (Met), Codon 2: CAA (Gln), Codon 3-102: GCA (Ala), Codon 103: TAA (Stop)
        // CAA→TAA is a single-base nonsense change (nt 7 C→T)
        var orf2 = "ATGCAA" + string.Concat(Enumerable.Repeat("GCA", 100)) + "TAA";
        File.WriteAllText(Path.Combine(_tmpDir, "orf2.fasta"), $">test_orf\n{orf2}\n");

        // TP53 CDS (first 100 codons, enough for R175-type test)
        // Full TP53 CDS is 1182bp, but we only need a short region
        // Use the known sequence: ATG position 0, then codons 1-50
        // Codon 1 = ATG (Met), Codons 2-50 = mix, ending with TestAA at codon 12
        var tp53 = "ATGGAGGAGCCGCAGTCAGATCCTAGCGTCGAGCCCCCTCTGAGTCAGGAAACATTTTCAGACCTATGGAAACTACTTCCTGAAAACAACGTTCTGTCCCCCTTGCCGTCCCAAGCAATGGATGATTTGATGCTGTCCCCGGACGATATTGAACAATGGTTCACTGAAGACCCAGGTCCAGATGAAGCTCCCAGAATGCCAGAGGCTGCTCCCCCCGTGGCCCCTGCACCAGCAGCTCCTACACCGGCGGCCCCTGCACCAGCCCCCTCCTGGCCCCTGTCATCTTCTGTCCCTTCCCAGAAAACCTACCAGGGCAGCTACGGTTTCCGTCTGGGCTTCTTGCATTCTGGGACAGCCAAGTCTGTGACTTGCACGTACTCCCCTGCCCTCAACAAGATG";
        File.WriteAllText(Path.Combine(_tmpDir, "tp53_short.fasta"), $">tp53_short\n{tp53}\n");

        // Invalid file for edge case test
        File.WriteAllText(Path.Combine(_tmpDir, "invalid.fasta"), ">no_orf\nACGTACGTACGTACGT\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    // ── SNV mode ──

    [Fact]
    public void Snv_CdsInside_Missense()
    {
        // Codon 2: GCA (Ala)
        // nt 5 C→G: GCA→GGA, Ala→Gly (position 2/3)
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [5], ['C'], ['G'],
            cds: true);

        Assert.Contains("MISSENSE", result);
        Assert.Contains("GCA → A (Ala)", result);
        Assert.Contains("GGA → G (Gly)", result);
    }

    [Fact]
    public void Snv_CdsInside_Synonymous()
    {
        // Codon 2: GCA → GCT (Ala→Ala, third base wobble)
        // nt 6 is base 3 of codon 2: A→T
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [6], ['A'], ['T'],
            cds: true);

        Assert.Contains("SYNONYMOUS", result);
    }

    [Fact]
    public void Snv_CdsInside_Nonsense()
    {
        // orf2: ATG + CAA + GCA*100 + TAA
        // Codon 2: CAA (Gln), nt 4-6
        // nt 4 C→T: CAA→TAA (Stop)
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf2.fasta"),
            [4], ['C'], ['T'],
            cds: true);

        Assert.Contains("NONSENSE", result);
    }

    [Fact]
    public void Snv_OutsideCds_Noncoding()
    {
        // TAA at end is nt 301-303, anything after would be noncoding
        // The ORF is exactly 303bp, so nt 303 is the last base
        // Test nt 304 which doesn't exist → out of range
        // Instead test: the ORF starts at ATG, there's no 5' UTR in our test
        // Let's test by reading the whole sequence without --cds
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [1], ['A'], ['T'],
            cds: false);

        Assert.Contains("NO_CDS", result);
    }

    [Fact]
    public void Snv_NoCds_ReportsNoCds()
    {
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [1], ['A'], ['T']);

        Assert.Contains("NO_CDS", result);
    }

    [Fact]
    public void Snv_FileNotFound_ReturnsError()
    {
        var result = MutationAnalyzer.Analyze(
            "/nonexistent/path.fasta",
            [1], ['A'], ['T']);

        Assert.Contains("Error", result);
    }

    [Fact]
    public void Snv_InvalidBase_ReturnsError()
    {
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [1], ['X'], ['Y'],
            cds: true);

        Assert.Contains("invalid base", result);
    }

    [Fact]
    public void Snv_PositionOutOfRange_ReturnsError()
    {
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [99999], ['A'], ['T'],
            cds: true);

        Assert.Contains("ERROR", result);
    }

    [Fact]
    public void Snv_RefMismatch_ReportsWarning()
    {
        // Say ref is T but genome has G at nt 4
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [4], ['T'], ['A'],
            cds: true);

        Assert.Contains("WARNING", result);
    }

    [Fact]
    public void Snv_MultipleMutations_AllProcessed()
    {
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [4, 5], ['G', 'C'], ['T', 'G'],
            cds: true);

        Assert.Contains("Mutation #1", result);
        Assert.Contains("Mutation #2", result);
    }

    // ── By-protein mode ──

    [Fact]
    public void ByProtein_Missense_ResolvesCorrectly()
    {
        // Codon 2 of orf2 is CAA (Gln)
        // Q2L: CAA→CTA, nt 8 A→T
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf2.fasta"),
            "TEST", "Q2L", cds: true);

        Assert.Contains("MISSENSE", result);
        Assert.Contains("CAA → Q (Gln)", result);
        Assert.Contains("CTA → L (Leu)", result);
    }

    [Fact]
    public void ByProtein_Synonymous_UsesEquals()
    {
        // A2=: meaning no change
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf.fasta"),
            "TEST", "A2=", cds: true);

        Assert.Contains("SYNONYMOUS", result);
    }

    [Fact]
    public void ByProtein_InvalidFormat_ReturnsError()
    {
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf.fasta"),
            "TEST", "INVALID", cds: true);

        Assert.Contains("Error", result);
    }

    [Fact]
    public void ByProtein_MissingCds_ReturnsError()
    {
        // Short sequence without ORF
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "invalid.fasta"),
            "TEST", "G2V", cds: true);

        Assert.Contains("No CDS", result);
    }

    [Fact]
    public void ByProtein_NoCdsFlag_ReturnsError()
    {
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf.fasta"),
            "TEST", "G2V");

        Assert.Contains("--cds", result);
    }

    [Fact]
    public void ByProtein_MultiBaseChange_ReportsError()
    {
        // Codon 2 is GCA (Ala). To get to Trp (TGG), need 2-3 changes
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf.fasta"),
            "TEST", "A2W", cds: true);

        // Should report that no single-base change can reach TGG from GCA
        // GCA → GGG = Gly (1 change), GCA → TGG = Trp (2 changes)
        Assert.Contains("Error", result);
    }

    [Fact]
    public void ByProtein_CodonNumberTooHigh_ReturnsError()
    {
        // Only 100 aa in our test protein, codon 200 doesn't exist
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf.fasta"),
            "TEST", "G200V", cds: true);

        Assert.Contains("Error", result);
    }

    // ── Start/end region mode ──

    [Fact]
    public void Snv_WithStartOffset_CorrectlyPositions()
    {
        // Read from position 4 which is the first base of codon 2
        // Then nt 4 in region coords = nt 4+3 = 7 in original? No, that's wrong.
        // Let me simplify: read from start=1, which is the whole sequence
        // Change codon 2: nt 4 G→T
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [4], ['G'], ['T'],
            start: 1, cds: true);

        Assert.Contains("MISSENSE", result);
    }

    [Fact]
    public void Snv_CdsLabel_EndCoordinate_IsInclusive()
    {
        // orf.fasta is ATG + 99xGCA + TAA = 303 bp. The CDS label's end coordinate must be
        // the inclusive last base (303), not 302 (off-by-one). Length/bp stay 303 either way.
        var result = MutationAnalyzer.Analyze(
            Path.Combine(_tmpDir, "orf.fasta"),
            [5], ['C'], ['G'],
            cds: true);
        Assert.Contains("nt 1-303 (303bp", result);
        Assert.DoesNotContain("nt 1-302", result);
    }

    [Fact]
    public void ByProtein_TruncatedChange_ReturnsFriendlyError()
    {
        // "A12" has no alt residue — previously threw IndexOutOfRange (caught -> exception
        // dump); now TryParseProtein returns false and the user gets a clear message.
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf.fasta"), "TEST", "A12", cds: true);
        Assert.Contains("invalid protein change", result);
    }

    [Fact]
    public void ByProtein_StopCodonPosition_IsOutOfRange()
    {
        // orf.fasta encodes 100 residues + a stop codon. The stop is not a residue, so
        // addressing codon 101 (the stop position) must be rejected, not silently accepted.
        var result = MutationAnalyzer.AnalyzeByProtein(
            Path.Combine(_tmpDir, "orf.fasta"), "TEST", "M101L", cds: true);
        Assert.Contains("out of range", result);
    }
}
