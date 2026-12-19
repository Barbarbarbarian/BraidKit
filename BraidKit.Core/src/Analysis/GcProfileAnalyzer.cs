using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class GcProfileAnalyzer
{
    public static string Analyze(string filePath, int windowSize = 0, int step = 0, int start = 0, int end = 0,
        bool cds = false, bool skew = false, bool fourD = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;
        if (skew && fourD)
            return "Error: --skew and --4d are alternatives (plain GC skew vs 4d-site-restricted skew). Pick one.";

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
                {
                    sb.AppendLine($"# {record.Header}: skipped (not DNA/RNA)");
                    continue;
                }

                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0} bp");
                sb.AppendLine();

                if (!skew && !fourD)
                {
                    var (gc, at, n) = NucleotideHelper.ComputeGc(record.Sequence);
                    var overallGc = n > 0 ? (double)gc / n * 100 : 0;
                    sb.AppendLine("--- Summary ---");
                    sb.AppendLine($"  GC content:  {overallGc:F2}% ({gc:N0} bp)");
                    sb.AppendLine($"  AT content:  {(n > 0 ? (double)at / n * 100 : 0):F2}% ({at:N0} bp)");
                    sb.AppendLine($"  N bases:     {record.Length - n} ({(record.Length > 0 ? (double)(record.Length - n) / record.Length * 100 : 0):F2}%)");
                    sb.AppendLine();
                }

                // --4d restricts the skew readout to four-fold degenerate 3rd positions of a
                // predicted gene panel: those sites are invisible to protein-level selection, so
                // the skew there is pure mutation-history signal (origin/strand-bias work, BK-13).
                int[]? fourDPositions = null;
                if (fourD)
                {
                    fourDPositions = CollectFourDegenerateSites(record.Sequence);
                    if (fourDPositions.Length == 0)
                    {
                        sb.AppendLine("No four-fold degenerate sites found (need coding-frame ORFs ≥ 300 bp).");
                        sb.AppendLine();
                        continue;
                    }
                    sb.AppendLine($"4d sites: {fourDPositions.Length:N0} ({(double)fourDPositions.Length * 1000 / record.Length:F1}/kb)");
                    sb.AppendLine();
                }

                var effectiveWin = windowSize > 0 ? windowSize : (fourD ? Math.Max(1000, record.Length / 50) : Windowing.AutoWindowSize(record.Length));
                var effectiveStep = step > 0 ? step : Math.Max(1, effectiveWin / 4);

                var mode = fourD ? "4d-site GC skew" : skew ? "GC skew" : "GC content";
                sb.AppendLine($"--- Sliding Window {mode} Profile (window={effectiveWin}, step={effectiveStep}) ---");

                var windowCount = (record.Length - effectiveWin) / effectiveStep + 1;
                if (windowCount <= 0)
                {
                    sb.AppendLine("  (Sequence too short for sliding window)");
                    sb.AppendLine();
                    continue;
                }

                var windows = new (int pos, double value, int sites)[windowCount];
                for (int i = 0; i < windowCount; i++)
                {
                    int pos = i * effectiveStep;
                    var value = fourD
                        ? FourDSkew(record.Sequence, fourDPositions, pos, effectiveWin, out var siteCount)
                        : skew
                            ? Skew(record.Sequence.AsSpan(pos, effectiveWin))
                            : GcPct(record.Sequence.AsSpan(pos, effectiveWin));
                    var sites = fourD ? SiteCountIn(fourDPositions, pos, effectiveWin) : 0;
                    windows[i] = (pos + 1, value, sites);
                }

                if (windows.Length <= 40)
                    WriteFullProfile(sb, windows, skew || fourD, fourD);
                else
                    WriteSegmentProfile(sb, windows, record.Length, skew || fourD, fourD);

                WriteStats(sb, windows, record, fourDPositions);
                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    // ── metrics ──

    private static double GcPct(ReadOnlySpan<byte> seq)
    {
        var (gc, _, n) = NucleotideHelper.ComputeGc(seq);
        return n > 0 ? (double)gc / n * 100 : 0;
    }

    /// <summary>GC skew = (G−C)/(G+C) over the window, counted on the reference strand.</summary>
    private static double Skew(ReadOnlySpan<byte> seq)
    {
        long g = 0, c = 0;
        foreach (var b in seq)
        {
            if (b == (byte)Nucleotide.G) g++;
            else if (b == (byte)Nucleotide.C) c++;
        }
        return g + c > 0 ? (double)(g - c) / (g + c) : 0;
    }

    /// <summary>GC skew restricted to the 4d sites inside the window (sites are plus-strand positions).</summary>
    private static double FourDSkew(ReadOnlySpan<byte> seq, int[] sortedPositions, int pos, int window, out int siteCount)
    {
        long g = 0, c = 0;
        siteCount = 0;
        var end = pos + window;
        foreach (var p in sortedPositions)
        {
            if (p < pos) continue;
            if (p >= end) break;
            siteCount++;
            var b = seq[p];
            if (b == (byte)Nucleotide.G) g++;
            else if (b == (byte)Nucleotide.C) c++;
        }
        return g + c > 0 ? (double)(g - c) / (g + c) : 0;
    }

    private static int SiteCountIn(int[] sortedPositions, int pos, int window)
    {
        var end = pos + window;
        var count = 0;
        foreach (var p in sortedPositions)
        {
            if (p < pos) continue;
            if (p >= end) break;
            count++;
        }
        return count;
    }

    // ── 4d site collection ──

    /// <summary>
    /// Collect plus-strand 0-based coordinates of 4d 3rd positions from a non-overlapping
    /// predicted gene panel: OrfFinder (both strands, ≥300 bp, in-frame stop), overlaps resolved
    /// longest-first. Degeneracy is judged in each gene's own reading frame; the recorded G/C is
    /// read off the plus strand at that coordinate — strand-bias skew is a reference-strand
    /// property, so a reverse-strand gene's 3rd-position base contributes its plus-strand letter.
    /// </summary>
    private static int[] CollectFourDegenerateSites(byte[] seq)
    {
        var orfs = OrfFinder.FindAll(seq, new OrfOptions(MinLengthBp: 300, RequireStop: true, Strands: StrandSearch.Both));

        // Longest-first greedy overlap resolution — the cheap "predicted gene panel".
        var accepted = new List<(int Start0, int End0, char Strand)>();
        foreach (var orf in orfs) // FindAll returns longest-first
        {
            var s = orf.Start - 1;
            var e = orf.End - 1;
            if (accepted.Any(a => s <= a.End0 && a.Start0 <= e))
                continue;
            accepted.Add((s, e, orf.Strand));
        }

        var sites = new List<int>();
        foreach (var (s, e, strand) in accepted)
        {
            var len = e - s + 1;
            var codons = len / 3;
            for (var j = 0; j < codons; j++)
            {
                if (strand == '+')
                {
                    if (IsFourDegenerateLetters(seq[s + 3 * j], seq[s + 3 * j + 1]))
                        sites.Add(s + 3 * j + 2);
                }
                else
                {
                    // Codon letters read on the mRNA = complement of the plus-strand bases, right-to-left.
                    var c0 = Complement(seq[e - 3 * j]);
                    var c1 = Complement(seq[e - 3 * j - 1]);
                    if (IsFourDegenerateLetters(c0, c1))
                        sites.Add(e - 3 * j - 2);
                }
            }
        }

        sites.Sort();
        return sites.ToArray();
    }

    /// <summary>Four-fold degenerate families under the standard code (A=0 T=1 C=2 G=3):
    /// GC/GG/CC/AC/GT/CG/TC/CT — the 3rd base is free.</summary>
    private static bool IsFourDegenerateLetters(byte first, byte second)
        => (first, second) is (3, 2) or (3, 3) or (2, 2) or (0, 2) or (3, 1) or (1, 3) or (1, 2) or (2, 1);

    private static byte Complement(byte b) => b switch
    {
        (byte)Nucleotide.A => (byte)Nucleotide.T,
        (byte)Nucleotide.T => (byte)Nucleotide.A,
        (byte)Nucleotide.C => (byte)Nucleotide.G,
        (byte)Nucleotide.G => (byte)Nucleotide.C,
        _ => b,
    };

    // ── output ──

    private static void WriteFullProfile(StringBuilder sb, (int pos, double value, int sites)[] windows, bool showSkew, bool fourD)
    {
        if (showSkew)
        {
            if (fourD)
            {
                sb.AppendLine($"  {"Pos",8}  {"Skew",7}  {"4dSites",7}  Bar");
                sb.AppendLine($"  {"--------",8}  {"-------",7}  {"-------",7}  ---");
                foreach (var (pos, value, sites) in windows)
                    sb.AppendLine($"  {FormatPos(pos),8}  {FormatSkew(value, sites),7}  {sites,7}  {SkewBar(value)}");
            }
            else
            {
                sb.AppendLine($"  {"Pos",8}  {"Skew",7}  Bar");
                sb.AppendLine($"  {"--------",8}  {"-------",7}  ---");
                foreach (var (pos, value, _) in windows)
                    sb.AppendLine($"  {FormatPos(pos),8}  {SignedSkew(value),7}  {SkewBar(value)}");
            }
        }
        else
        {
            sb.AppendLine($"  {"Pos",8}  {"GC%",7}  Bar");
            sb.AppendLine($"  {"--------",8}  {"-------",7}  ---");
            foreach (var (pos, value, _) in windows)
            {
                var barLen = (int)(value / 100 * 40);
                sb.AppendLine($"  {FormatPos(pos),8}  {value,6:F2}%  {new string('█', Math.Max(0, barLen))}");
            }
        }
    }

    private static void WriteSegmentProfile(StringBuilder sb, (int pos, double value, int sites)[] windows, int seqLen, bool showSkew, bool fourD)
    {
        var targetSegments = Math.Min(32, Math.Max(8, windows.Length / 8));
        var segSize = windows.Length / targetSegments;

        sb.AppendLine($"  Showing {targetSegments} segments (of {windows.Length} windows):");
        if (showSkew)
        {
            var sitesHeader = fourD ? $"  {"4dSites",7}" : "";
            sb.AppendLine($"  {"Start",8}  {"End",8}  {"Skew",7}  {"StdDev",7}{sitesHeader}  Bar");
        }
        else
        {
            sb.AppendLine($"  {"Start",8}  {"End",8}  {"GC%",7}  {"StdDev",7}  Bar");
        }
        sb.AppendLine($"  {"--------",8}  {"--------",8}  {"-------",7}  {"-------",7}{(fourD ? $"  {"-------",7}" : "")}  ---");

        for (int s = 0; s < targetSegments; s++)
        {
            var start = s * segSize;
            var end = (s == targetSegments - 1) ? windows.Length : (s + 1) * segSize;
            var count = end - start;

            var mean = 0.0;
            for (int i = start; i < end; i++) mean += windows[i].value;
            mean /= count;

            var std = 0.0;
            for (int i = start; i < end; i++) std += (windows[i].value - mean) * (windows[i].value - mean);
            std = Math.Sqrt(std / count);

            var posStart = windows[start].pos;
            var posEnd = Math.Min(seqLen, windows[end - 1].pos + 1);

            if (showSkew && fourD)
            {
                var sites = 0;
                for (int i = start; i < end; i++) sites += windows[i].sites;
                sb.AppendLine($"  {FormatPos(posStart),8}  {FormatPos(posEnd),8}  {SignedSkew(mean),7}  {std,7:F3}  {sites,7}  {SkewBar(mean)}");
            }
            else if (showSkew)
            {
                sb.AppendLine($"  {FormatPos(posStart),8}  {FormatPos(posEnd),8}  {SignedSkew(mean),7}  {std,7:F3}  {SkewBar(mean)}");
            }
            else
            {
                var barLen = (int)(mean / 100 * 40);
                sb.AppendLine($"  {FormatPos(posStart),8}  {FormatPos(posEnd),8}  {mean,6:F2}%  {std,6:F2}%  {new string('█', Math.Max(0, barLen))}");
            }
        }
    }

    private static void WriteStats(StringBuilder sb, (int pos, double value, int sites)[] windows, SequenceRecord record, int[]? fourDPositions)
    {
        var avg = windows.Average(w => w.value);
        var min = windows.Min(w => w.value);
        var max = windows.Max(w => w.value);
        sb.AppendLine();
        if (fourDPositions is not null)
        {
            var overall = FourDSkew(record.Sequence, fourDPositions, 0, record.Length, out var total);
            sb.AppendLine($"  4d-site overall skew: {overall:F3}  Window avg: {avg:F3}  Min: {min:F3}  Max: {max:F3}  Sites: {total:N0}");
        }
        else
        {
            var (gc, _, n) = NucleotideHelper.ComputeGc(record.Sequence);
            var overallGc = n > 0 ? (double)gc / n * 100 : 0;
            sb.AppendLine($"  Overall: {overallGc:F2}%  Window avg: {avg:F2}%  Min: {min:F2}%  Max: {max:F2}%");
        }
    }

    private static string FormatSkew(double value, int sites) =>
        sites < 4 ? "n/a" : SignedSkew(value);

    private static string SignedSkew(double value) =>
        (value >= 0 ? "+" : "") + value.ToString("F3");

    private static string SkewBar(double value)
    {
        var len = (int)Math.Min(40, Math.Abs(value) * 40);
        return value >= 0 ? "+" + new string('█', len) : "-" + new string('█', len);
    }

    private static string FormatPos(int pos) => pos >= 1_000_000 ? $"{pos / 1_000_000.0:F1}M" :
                                                 pos >= 1_000 ? $"{pos / 1_000.0:F1}k" :
                                                 pos.ToString();
}
