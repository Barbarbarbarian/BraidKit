using BraidKit.Core.Analysis;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Tests for translate's variable-length code tables (BK-14): researcher-supplied hypotheses
/// executed deterministically via longest-prefix matching. The motivating case is the #30
/// conjecture — UCU/UCC consuming a 4th base to encode Proline while the rest stays triplet.
/// </summary>
public class TranslateAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public TranslateAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_tr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_tmpDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void QuadrupletEntry_ShadowsTriplet()
    {
        // Longest match wins: TCAG is consumed as one 4-base codon (P), not TCA + G.
        var code = Write("quad.code", """
            # mixed 3/4 code
            TCA S
            TCAG P
            """);
        var fasta = Write("q.fasta", ">q\nTCAGTCAGTCATCA\n");

        var report = TranslateAnalyzer.Analyze(fasta, codeFile: code);

        Assert.Contains("variable code: 2 codons, lengths 3-4 (longest-match)", report);
        // TCAG→P, TCAG→P, TCA→S, TCA→S: 4 codons from 14 bases (4+4+3+3).
        Assert.Contains("TCAG → P", report);
        Assert.Contains("TCA → S", report);
        Assert.Contains("4 codons", report);
    }

    [Fact]
    public void QuadrupletFamily_ExpressesThe30Hypothesis()
    {
        // All four TCAN quadruplets → P shadows the triplet TCA entirely: the mixed-code shape
        // the #30 verification needed (frame advances by 4 exactly at the escape family).
        var code = Write("pro4.code", string.Join("\n",
            "TCA S", "TCC S", "TCT S", "TCG S",
            "TCAG P", "TCAA P", "TCAC P", "TCAT P"));
        var fasta = Write("h.fasta", ">h\nTCAGTCATTCCCCT\n");

        var report = TranslateAnalyzer.Analyze(fasta, codeFile: code);

        // TCAG→P (4), TCAT→P (4), TCCC... TCC C? TCCC is not defined → TCC→S then C... unmatched X.
        Assert.Contains("TCAG → P", report);
        Assert.Contains("TCAT → P", report);
        Assert.Contains("TCC → S", report);
    }

    [Fact]
    public void UnmatchedPosition_AdvancesByMinLength_AsUnknown()
    {
        var code = Write("min.code", "AAA K");
        var fasta = Write("u.fasta", ">u\nCCAAAATT\n");

        var report = TranslateAnalyzer.Analyze(fasta, codeFile: code);

        // CCA unmatched (X, +3), AAA→K, TT tail unmatched (X, +3).
        Assert.Contains("AAA → K", report);
        Assert.Contains("(unmatched)", report);
    }

    [Fact]
    public void BadLine_ReportsLineNumber()
    {
        var code = Write("bad.code", "AAA K\nBROKEN\n");

        var report = TranslateAnalyzer.Analyze(Write("x.fasta", ">x\nAAA\n"), codeFile: code);

        Assert.Contains("line 2", report);
    }

    [Fact]
    public void DuplicateCodon_Rejected()
    {
        var code = Write("dup.code", "AAA K\nAAA M\n");

        var report = TranslateAnalyzer.Analyze(Write("x.fasta", ">x\nAAA\n"), codeFile: code);

        Assert.Contains("duplicate", report);
    }

    [Fact]
    public void Table_And_CodeFile_AreMutuallyExclusive()
    {
        var code = Write("t.code", "AAA K");
        var fasta = Write("x.fasta", ">x\nAAA\n");

        Assert.StartsWith("Error:", TranslateAnalyzer.Analyze(fasta, table: 1, codeFile: code));
    }

    [Fact]
    public void MissingCodeFile_FriendlyError()
        => Assert.StartsWith("Error:", TranslateAnalyzer.Analyze(
            Write("x.fasta", ">x\nAAA\n"), codeFile: Path.Combine(_tmpDir, "nope.code")));

    [Fact]
    public void VariableTable_Parses_URna_AndComments()
    {
        // U is accepted as T (RNA-style hypothesis files) and # comments are ignored.
        var table = VariableCodeTable.Parse("# comment\nAUG M\nACU T\n");
        var (protein, codons) = table.Translate([(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.G,
            (byte)Nucleotide.A, (byte)Nucleotide.C, (byte)Nucleotide.T], offset: 0);
        Assert.Equal("MT", AminoAcidHelper.ToString(protein));
        Assert.Equal(2, codons.Count);
        Assert.Equal((0, 3), codons[0]);
        Assert.Equal((3, 3), codons[1]);
    }
}
