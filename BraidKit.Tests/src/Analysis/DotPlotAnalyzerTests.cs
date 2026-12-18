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

    /// <summary>Deterministic pseudo-random sequence of A/C/G/T (xorshift32).</summary>
    private static string Noise(int length, uint seed = 0x2545F491u)
    {
        var chars = new char[length];
        var bases = "ACGT";
        uint state = seed | 1u;
        for (var i = 0; i < length; i++)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            chars[i] = bases[(int)(state >> 30) & 3];
        }
        return new string(chars);
    }

    /// <summary>Two ~78%-identical blocks (mutate roughly every 4th base).</summary>
    private static (string Tr, string Vr) DivergedPair(int length)
    {
        var tr = Noise(length, seed: 0x1234567u);
        var vr = tr.ToCharArray();
        for (var i = 3; i < length; i += 4)
        {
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

    // ── test seams ──

    private sealed record PairRow(int PosA, int PosB, double Sim);

    // \r? — AppendLine emits \r\n on Windows and $ alone would not match the trailing \r.
    private static readonly Regex RowRegex = new(@"^\s+\d+\s+(\d[\d,]*)-(\d[\d,]*)\s+(\d[\d,]*)-(\d[\d,]*)\s+(0\.\d+)\r?$",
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
