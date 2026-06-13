using System.Globalization;
using BraidKit.Core.Analysis;

namespace BraidKit.Tests.Analysis;

public class KmerAnalyzerTests : IDisposable
{
    private readonly string _tmpDir;

    public KmerAnalyzerTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"braidkit_kmer_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, true); } catch { }
    }

    [Fact]
    public void ConditionalEntropyCurve_H_IsCumulative_DeltaH_IsIncrement()
    {
        // Before the fix, the "H(n)" and "ΔH(n)" columns printed the same conditional-entropy
        // value twice. After the fix, H(n) is the cumulative joint entropy (sum of increments)
        // and ΔH(n) is the increment at n.
        var seq = string.Concat(Enumerable.Repeat("ACGTACGT", 40)); // 320 bp
        File.WriteAllText(Path.Combine(_tmpDir, "k.fasta"), $">k\n{seq}\n");

        var report = KmerAnalyzer.Analyze(Path.Combine(_tmpDir, "k.fasta"), maxN: 4);

        var lines = report.Split('\n');
        int idx = Array.IndexOf(lines, lines.First(l => l.Contains("Conditional Entropy Curve")));

        var rows = new List<(int n, double h, double dh)>();
        bool seenTable = false;
        for (int i = idx + 1; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0) { if (seenTable) break; else continue; }
            var p = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 3
                && int.TryParse(p[0], out var nVal)
                && double.TryParse(p[1], CultureInfo.InvariantCulture, out var hVal)
                && double.TryParse(p[2], CultureInfo.InvariantCulture, out var dhVal))
            {
                rows.Add((nVal, hVal, dhVal));
                seenTable = true;
            }
        }

        Assert.True(rows.Count >= 2, "expected at least 2 rows in the conditional entropy curve");
        // H(1) == ΔH(1) (cumulative of the first increment), but for n >= 2 they must differ.
        Assert.Equal(rows[0].h, rows[0].dh, 3);
        Assert.NotEqual(rows[1].h, rows[1].dh);
        // Cumulative invariant: H(2) == H(1) + ΔH(2)
        Assert.Equal(rows[0].h + rows[1].dh, rows[1].h, 3);
    }
}
