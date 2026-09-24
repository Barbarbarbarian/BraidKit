using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class RepeatArrayAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public RepeatArrayAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_repeatarray_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static readonly char[] Bases = ['A', 'C', 'G', 'T'];

    /// <summary>Deterministic ACGT filler (LCG) — tests never depend on runtime RNG.</summary>
    private static string LcgBases(ref ulong state, int count)
    {
        var sb = new System.Text.StringBuilder(count);
        for (var i = 0; i < count; i++)
        {
            state = state * 6364136223846793005UL + 1442695040888963407UL;
            sb.Append(Bases[(int)((state >> 33) & 3)]);
        }
        return sb.ToString();
    }

    private static string Mutate(string unit, int position)
    {
        var idx = Array.IndexOf(Bases, unit[position]);
        var chars = unit.ToCharArray();
        chars[position] = Bases[(idx + 1) & 3];
        return new string(chars);
    }

    /// <summary>
    /// Gold standard in the shape of the ART discovery moment (Yoon et al. 2026, Fig 1F):
    /// 14 copies of a 16-nt repeat family with 0-2 substitutions per copy, spacers
    /// 120-180 nt, filler on both ends.
    /// </summary>
    private static string BuildArtStyleArray()
    {
        const string pattern = "CATGTGTATCGCATGT";
        var state = 0x12345678UL;
        var sb = new System.Text.StringBuilder();
        sb.Append(LcgBases(ref state, 200));
        for (var copy = 0; copy < 14; copy++)
        {
            var unit = pattern;
            var p = (copy * 5) % 16;
            if (copy % 3 >= 1)
                unit = Mutate(unit, p);
            if (copy % 3 == 2)
                unit = Mutate(unit, (p + 7) % 16);
            sb.Append(unit);
            if (copy < 13)
                sb.Append(LcgBases(ref state, 120 + (copy * 13) % 61));
        }
        sb.Append(LcgBases(ref state, 200));
        return sb.ToString();
    }

    private string WriteFasta(string name, string sequence)
    {
        var path = Path.Combine(_tmpDir, name);
        File.WriteAllText(path, $">{name}\n{sequence}\n");
        return path;
    }

    // ── FASTA path ────────────────────────────────────────────────────────────

    [Fact]
    public void ArtStyleArray_IsDetected_WithConsensusAndSignificance()
    {
        var path = WriteFasta("fig1f.fasta", BuildArtStyleArray());

        var report = RepeatArrayAnalyzer.Analyze(path);

        Assert.DoesNotContain("Error:", report);
        Assert.Contains("Array 1 — 14 copies of a 16 nt repeat", report);
        Assert.Contains("Consensus: CATGTGTATCGCATGT", report);
        // Spacer lengths 120 + (copy*13)%61 → max residue 56, so the true range is 120-176.
        Assert.Contains("Spacers: 120-176 nt", report);
        Assert.Matches(@"p = 0\.0\d+", report); // significant against shuffle nulls
    }

    [Fact]
    public void CrisprScaleArray_IsDetected_AndReportsPalindromicCore()
    {
        // 27-nt repeat carrying GCGATCGC, an exact self-complementary 8-mer; spacers
        // 39-51 nt keep start-to-start spacing (66-78) inside the default band.
        const string pattern = "TTGCGATCGCTATGGTTGCGATCGCTA";
        var state = 0xABCDEF01UL;
        var sb = new System.Text.StringBuilder();
        sb.Append(LcgBases(ref state, 150));
        for (var copy = 0; copy < 8; copy++)
        {
            var unit = copy % 2 == 1 ? Mutate(pattern, (copy * 7) % 27) : pattern;
            sb.Append(unit);
            if (copy < 7)
                sb.Append(LcgBases(ref state, 39 + (copy * 5) % 13));
        }
        sb.Append(LcgBases(ref state, 150));
        var path = WriteFasta("crispr.fasta", sb.ToString());

        var report = RepeatArrayAnalyzer.Analyze(path);

        Assert.Contains("Array 1 — 8 copies of a 27 nt repeat", report);
        Assert.Contains("Palindromic core:", report);
        Assert.Contains("GCGATCGC", report);
    }

    [Fact]
    public void RandomSequence_ReportsNoArrays()
    {
        var state = 0xDEADBEEFUL;
        var path = WriteFasta("noise.fasta", LcgBases(ref state, 2000));

        var report = RepeatArrayAnalyzer.Analyze(path);

        Assert.Contains("No repeat arrays found", report);
    }

    [Fact]
    public void MultiRecordFasta_AnalyzesEachRecord()
    {
        var state = 7UL;
        var path = Path.Combine(_tmpDir, "multi.fasta");
        File.WriteAllText(path, $">empty\n{LcgBases(ref state, 500)}\n>with_array\n{BuildArtStyleArray()}\n");

        var report = RepeatArrayAnalyzer.Analyze(path);

        Assert.Contains("# empty", report);
        Assert.Contains("# with_array", report);
        Assert.Contains("No repeat arrays found", report);
        Assert.Contains("Array 1 — 14 copies of a 16 nt repeat", report);
    }

    // ── GenBank path: coding-repeat exclusion ─────────────────────────────────

    [Fact]
    public void GenBank_CodingRepeat_IsExcludedNotCalled()
    {
        // Three exact 30-nt copies at 60-nt spacing (mod 3), entirely inside one CDS —
        // the paper's coding-repeat signature. The detector still finds the structure;
        // the analyzer must classify it as coding periodicity, not an array.
        const string repeat = "ACCGTTAAGGCATGGCTAACCGGTTAGCTA";
        var state = 99UL;
        var seq = new System.Text.StringBuilder();
        seq.Append(LcgBases(ref state, 60));
        for (var copy = 0; copy < 3; copy++)
        {
            seq.Append(repeat);
            if (copy < 2)
                seq.Append(LcgBases(ref state, 30));
        }
        seq.Append(LcgBases(ref state, 60));

        var gb = new System.Text.StringBuilder();
        gb.AppendLine("LOCUS       TESTCOD    270 bp    DNA     linear   BCT 24-SEP-2026");
        gb.AppendLine("DEFINITION  synthetic coding repeat");
        gb.AppendLine("ACCESSION   TESTCOD");
        gb.AppendLine("FEATURES             Location/Qualifiers");
        gb.AppendLine("     source          1..270");
        gb.AppendLine("                     /organism=\"Synthetic\"");
        gb.AppendLine("     CDS             1..270");
        gb.AppendLine("                     /gene=\"repA\"");
        gb.AppendLine("ORIGIN");
        var s = seq.ToString();
        for (var offset = 0; offset < s.Length; offset += 60)
            gb.AppendLine($"        {offset + 1,6} {s.Substring(offset, Math.Min(60, s.Length - offset))}");
        gb.AppendLine("//");
        var path = Path.Combine(_tmpDir, "coding.gb");
        File.WriteAllText(path, gb.ToString());

        var report = RepeatArrayAnalyzer.Analyze(path);

        Assert.DoesNotContain("Error:", report);
        Assert.DoesNotContain("Array 1", report);
        Assert.Contains("Coding repeat (excluded) 1", report);
        Assert.Contains("inside CDS repA", report);
    }
}
