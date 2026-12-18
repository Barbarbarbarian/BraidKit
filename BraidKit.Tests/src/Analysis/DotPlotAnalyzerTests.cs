using System.Globalization;
using System.Text.RegularExpressions;
using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

/// <summary>
/// Tests for dot-plot's <c>pairs</c> output (BK-6): top-N non-overlapping high-similarity window
/// pairs with coordinates + identity. The motivating failure: a DGR-style TR/VR pair (identity
/// ~0.78, a few hundred bp apart) is invisible in the ASCII matrix under background scatter —
/// the list form must surface it with coordinates an agent can act on.
/// </summary>
public class DotPlotAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public DotPlotAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_dotplot_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    private string WriteFasta(string name, params string[] seqs)
    {
        var path = Path.Combine(_tmpDir, name);
        var i = 1;
        File.WriteAllText(path, string.Join("\n", seqs.Select(s => $">s{i++} {name} ctg\n{s}\n")));
        return path;
    }

    /// <summary>Deterministic pseudo-random sequence of A/C/G/T (xorshift32). The warm-up round
    /// decorrelates adjacent seeds — a bare `seed | 1` made 22 and 23 produce identical streams.</summary>
    private static string Noise(int length, uint seed = 0x2545F491u)
    {
        var chars = new char[length];
        var bases = "ACGT";
        uint state = seed == 0 ? 0x9E3779B9u : seed;
        state ^= state << 13; state ^= state >> 17; state ^= state << 5; // warm-up
        for (var i = 0; i < length; i++)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            chars[i] = bases[(int)(state >> 30) & 3];
        }
        return new string(chars);
    }

    /// <summary>
    /// Two ~75%-identical blocks: mutate a random ~25% of positions. The randomness matters —
    /// periodic mutation (every 4th base) starves exact-k-mer seeds by construction (no run of 8
    /// matches survives), while real divergence leaves intact k-mers for the seed index to find.
    /// </summary>
    private static (string Tr, string Vr) DivergedPair(int length)
    {
        var tr = Noise(length, seed: 0x1234567u);
        var vr = tr.ToCharArray();
        uint state = 0xDEADBEEFu;
        for (var i = 0; i < length; i++)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            if ((state & 3) != 0) continue; // mutate ~1 in 4 positions, randomly placed
            vr[i] = vr[i] switch { 'A' => 'G', 'G' => 'C', 'C' => 'T', _ => 'A' };
        }
        return (tr, new string(vr));
    }

    [Fact]
    public void Pairs_LocatesDivergedOffDiagonalPair()
    {
        // TR at 101-200, 370 bp of noise, VR at 571-670 (the Hankyphage geometry from BK-6).
        var (tr, vr) = DivergedPair(100);
        var seq = Noise(100, 77) + tr + Noise(370) + vr + Noise(100, 88);
        var path = WriteFasta("dgr.fasta", seq);

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 50, stepSize: 10, format: "pairs",
            minSimilarity: 0.6);

        var rows = ParseRows(report);
        Assert.NotEmpty(rows);
        // The best pair must sit in the TR/VR blocks, not on the diagonal band.
        var best = rows[0];
        Assert.InRange(best.PosA, 90, 160);
        Assert.InRange(best.PosB, 560, 680);
        Assert.True(best.PosB - best.PosA > 200, $"pair not off-diagonal: A={best.PosA} B={best.PosB}");
    }

    [Fact]
    public void Pairs_SelfComparison_ExcludesDiagonalAndMirror()
    {
        var (tr, vr) = DivergedPair(100);
        var seq = Noise(100, 77) + tr + Noise(370) + vr + Noise(100, 88);
        var path = WriteFasta("self.fasta", seq);

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 50, stepSize: 10, format: "pairs",
            minSimilarity: 0.6, topN: 15);

        var rows = ParseRows(report);
        Assert.NotEmpty(rows);
        // No trivial near-diagonal pairs, and no mirrored duplicates (upper triangle only).
        Assert.All(rows, r => Assert.True(Math.Abs(r.PosB - r.PosA) >= 50,
            $"diagonal pair reported: A={r.PosA} B={r.PosB}"));
        var aWindows = rows.Select(r => r.PosA).ToList();
        Assert.Equal(aWindows.Count, aWindows.Distinct().Count());
    }

    [Fact]
    public void Pairs_Join_LinksRecordsAcrossContigs()
    {
        // Same diverged pair split across two contigs: invisible per-record, found via --join,
        // coordinates mapped to contig:position.
        var (tr, vr) = DivergedPair(100);
        var ctg1 = Noise(80, 5) + tr + Noise(60, 6);
        var ctg2 = Noise(70, 7) + vr + Noise(90, 8);
        var path = WriteFasta("joined.fasta", ctg1, ctg2);

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 50, stepSize: 10, format: "pairs",
            minSimilarity: 0.6, join: true);

        Assert.Contains("2 records joined", report);
        var rows = ParseMappedRows(report);
        Assert.NotEmpty(rows);
        Assert.Contains(rows, r => r.A.StartsWith("s1") && r.B.StartsWith("s2"));
        Assert.DoesNotContain(report, "(spacer)");
    }

    [Fact]
    public void Pairs_NoCandidates_GivesGuidance()
    {
        var path = WriteFasta("unrelated.fasta", Noise(400, 1), Noise(400, 2));

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 50, stepSize: 10, format: "pairs",
            minSimilarity: 0.9);

        Assert.Contains("No window pairs", report);
        Assert.Contains("lowering", report);
    }

    [Fact]
    public void Pairs_LargeInput_CompletesAndFindsPair()
    {
        // BK-10 regression: the brute-force matrix overflowed int past ~460 kb (7.9e9 cells at
        // w=60/s=10) and 442 kb already took 20+ minutes. The seed index must handle ~500 kb in
        // seconds and still find the diverged pair.
        var (tr, vr) = DivergedPair(500);
        var seq = Noise(200_000, 21) + tr + Noise(300_000, 22) + vr + Noise(200_000, 23);
        var path = WriteFasta("big.fasta", seq);

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 60, stepSize: 10, format: "pairs",
            minSimilarity: 0.7, topN: 5);

        var rows = ParseRows(report);
        Assert.NotEmpty(rows);
        var best = rows[0];
        Assert.InRange(best.PosA, 200_000, 200_600);
        Assert.InRange(best.PosB, 500_500, 501_100);
    }

    [Fact]
    public void Pairs_TooLowSimForSize_FailsFastWithGuidance()
    {
        // Seeds cannot see ~0.3-identity pairs (no intact k-mers survive); on a large input the
        // engine must refuse with guidance instead of grinding blind for tens of seconds.
        var path = WriteFasta("big2.fasta", Noise(300_000, 31));

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 60, stepSize: 10, format: "pairs",
            minSimilarity: 0.3);

        Assert.Contains("Error:", report);
        Assert.Contains("min-sim", report);
    }

    [Fact]
    public void Pairs_LowSimilarity_SmallInput_UsesBruteFallback()
    {
        // The exact all-pairs scan remains reachable for faint pairs on small inputs (~0.5
        // identity with min-sim 0.3 rides the brute-force fallback, not the seed index).
        var tr = Noise(200, 51);
        var vrArr = tr.ToCharArray();
        uint state = 0xC0FFEEu;
        for (var i = 0; i < vrArr.Length; i++)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            if ((state & 1) != 0) continue; // mutate ~half the positions → ~0.5 identity
            vrArr[i] = vrArr[i] switch { 'A' => 'G', 'G' => 'C', 'C' => 'T', _ => 'A' };
        }
        var seq = Noise(300, 52) + tr + Noise(370, 53) + new string(vrArr) + Noise(300, 54);
        var path = WriteFasta("faint.fasta", seq);

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 50, stepSize: 10, format: "pairs",
            minSimilarity: 0.3);

        var rows = ParseRows(report);
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.True(r.Sim >= 0.3));
    }

    [Fact]
    public void Ascii_HugeInput_RefusedWithGuidance()
    {
        // ascii/data materialize the full matrix — same BK-10 overflow, guarded with guidance
        // instead of an OverflowException.
        var path = WriteFasta("big3.fasta", Noise(500_000, 61));

        var report = DotPlotAnalyzer.Analyze(path, windowSize: 60, stepSize: 10, format: "ascii");

        Assert.Contains("too large", report);
        Assert.Contains("--format pairs", report);
    }

    // ── test seams ──

    private sealed record PairRow(int PosA, int PosB, double Sim);

    // \r? — AppendLine emits \r\n on Windows and $ alone would not match the trailing \r.
    private static readonly Regex RowRegex = new(@"^\s+\d+\s+(\d[\d,]*)-(\d[\d,]*)\s+(\d[\d,]*)-(\d[\d,]*)\s+(\d\.\d+)\r?$",
        RegexOptions.Multiline);

    private static List<PairRow> ParseRows(string report) =>
        RowRegex.Matches(report)
            .Select(m => new PairRow(int.Parse(m.Groups[1].Value.Replace(",", "")),
                int.Parse(m.Groups[3].Value.Replace(",", "")), double.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture)))
            .ToList();

    private sealed record MappedRow(string A, string B, double Sim);

    private static readonly Regex MappedRegex = new(@"^\s+\d+\s+(\S+)\s+(\S+)\s+(0\.\d+)\r?$",
        RegexOptions.Multiline);

    private static List<MappedRow> ParseMappedRows(string report) =>
        MappedRegex.Matches(report)
            .Where(m => m.Groups[1].Value.Contains(':'))
            .Select(m => new MappedRow(m.Groups[1].Value, m.Groups[2].Value,
                double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)))
            .ToList();
}
