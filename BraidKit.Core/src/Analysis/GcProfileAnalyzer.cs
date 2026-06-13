using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class GcProfileAnalyzer
{
    public static string Analyze(string filePath, int windowSize = 0, int step = 0, int start = 0, int end = 0, bool cds = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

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

                int gc = 0, at = 0, n = 0;
                for (int i = 0; i < record.Length; i++)
                {
                    if (record.Sequence[i] < 4)
                    {
                        if (record.Sequence[i] is 2 or 3) gc++;
                        else at++;
                        n++;
                    }
                }

                var overallGc = n > 0 ? (double)gc / n * 100 : 0;
                sb.AppendLine("--- Summary ---");
                sb.AppendLine($"  GC content:  {overallGc:F2}% ({gc:N0} bp)");
                sb.AppendLine($"  AT content:  {(n > 0 ? (double)at / n * 100 : 0):F2}% ({at:N0} bp)");
                sb.AppendLine($"  N bases:     {record.Length - n} ({(record.Length > 0 ? (double)(record.Length - n) / record.Length * 100 : 0):F2}%)");
                sb.AppendLine();

                var effectiveWin = windowSize > 0 ? windowSize : AutoWindowSize(record.Length);
                var effectiveStep = step > 0 ? step : Math.Max(1, effectiveWin / 4);

                sb.AppendLine($"--- Sliding Window GC Profile (window={effectiveWin}, step={effectiveStep}) ---");

                var windowCount = (record.Length - effectiveWin) / effectiveStep + 1;
                if (windowCount <= 0)
                {
                    sb.AppendLine("  (Sequence too short for sliding window)");
                    sb.AppendLine();
                    continue;
                }

                var windows = new (int pos, double gcPct)[windowCount];
                for (int i = 0; i < windowCount; i++)
                {
                    int pos = i * effectiveStep;
                    int wgc = 0, wn = 0;
                    var slice = record.Sequence.AsSpan(pos, effectiveWin);
                    for (int j = 0; j < slice.Length; j++)
                    {
                        if (slice[j] < 4)
                        {
                            if (slice[j] is 2 or 3) wgc++;
                            wn++;
                        }
                    }
                    windows[i] = (pos + 1, wn > 0 ? (double)wgc / wn * 100 : 0);
                }

                if (windows.Length <= 40)
                {
                    WriteFullProfile(sb, windows);
                }
                else
                {
                    WriteSegmentProfile(sb, windows, record.Length);
                }

                WriteStats(sb, windows, overallGc);
                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static int AutoWindowSize(int seqLen)
    {
        if (seqLen < 200) return 25;
        if (seqLen < 2_000) return 50;
        if (seqLen < 20_000) return 200;
        if (seqLen < 200_000) return 1_000;
        if (seqLen < 2_000_000) return 5_000;
        return 10_000;
    }

    private static void WriteFullProfile(StringBuilder sb, (int pos, double gcPct)[] windows)
    {
        sb.AppendLine($"  {"Pos",8}  {"GC%",7}  Bar");
        sb.AppendLine($"  {"--------",8}  {"-------",7}  ---");

        foreach (var (pos, gcPct) in windows)
        {
            var barLen = (int)(gcPct / 100 * 40);
            var bar = new string('█', Math.Max(0, barLen));
            sb.AppendLine($"  {FormatPos(pos),8}  {gcPct,6:F2}%  {bar}");
        }
    }

    private static void WriteSegmentProfile(StringBuilder sb, (int pos, double gcPct)[] windows, int seqLen)
    {
        var targetSegments = Math.Min(32, Math.Max(8, windows.Length / 8));
        var segSize = windows.Length / targetSegments;

        sb.AppendLine($"  Showing {targetSegments} segments (of {windows.Length} windows):");
        sb.AppendLine($"  {"Start",8}  {"End",8}  {"GC%",7}  {"StdDev",7}  Bar");
        sb.AppendLine($"  {"--------",8}  {"--------",8}  {"-------",7}  {"-------",7}  ---");

        for (int s = 0; s < targetSegments; s++)
        {
            var start = s * segSize;
            var end = (s == targetSegments - 1) ? windows.Length : (s + 1) * segSize;
            var count = end - start;

            var mean = 0.0;
            for (int i = start; i < end; i++) mean += windows[i].gcPct;
            mean /= count;

            var std = 0.0;
            for (int i = start; i < end; i++) std += (windows[i].gcPct - mean) * (windows[i].gcPct - mean);
            std = Math.Sqrt(std / count);

            var posStart = windows[start].pos;
            var posEnd = Math.Min(seqLen, windows[end - 1].pos + 1);
            var barLen = (int)(mean / 100 * 40);
            var bar = new string('█', Math.Max(0, barLen));

            sb.AppendLine($"  {FormatPos(posStart),8}  {FormatPos(posEnd),8}  {mean,6:F2}%  {std,6:F2}%  {bar}");
        }
    }

    private static void WriteStats(StringBuilder sb, (int pos, double gcPct)[] windows, double overallGc)
    {
        var avg = windows.Average(w => w.gcPct);
        var min = windows.Min(w => w.gcPct);
        var max = windows.Max(w => w.gcPct);
        sb.AppendLine();
        sb.AppendLine($"  Overall: {overallGc:F2}%  Window avg: {avg:F2}%  Min: {min:F2}%  Max: {max:F2}%");
    }

    private static string FormatPos(int pos) => pos >= 1_000_000 ? $"{pos / 1_000_000.0:F1}M" :
                                                 pos >= 1_000 ? $"{pos / 1_000.0:F1}k" :
                                                 pos.ToString();
}
