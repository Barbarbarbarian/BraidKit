using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class EntropyAnalyzer
{
    public static string Analyze(string filePath, int windowSize = 0, int step = 0, string encoding = "raw", int start = 0, int end = 0, bool cds = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0} {GetTypeLabel(record.Type)}");
                sb.AppendLine();

                ReadOnlySpan<byte> seq = record.Sequence;

                double[] signal;
                int alphabetSize;

                if (encoding == "gc" && record.Type == SequenceType.DNA)
                {
                    sb.AppendLine("Encoding: GC bias (G/C=1, A/T=0)");
                    signal = record.ToNumeric(NumericEncoding.GCBias);
                    alphabetSize = 2;
                }
                else
                {
                    sb.AppendLine("Encoding: raw symbol");
                    signal = NumericEncoder.Encode(seq, record.Type, NumericEncoding.RawNumeric);
                    alphabetSize = record.Type switch
                    {
                        SequenceType.DNA => 4,
                        SequenceType.RNA => 4,
                        SequenceType.Protein => 20,
                        _ => (int)signal.Distinct().Count()
                    };
                }

                var hMax = alphabetSize > 1 ? Math.Log2(alphabetSize) : 1.0;

                var overall = ComputeEntropy(signal);
                var normPct = overall / hMax * 100;

                sb.AppendLine();
                sb.AppendLine($"--- Overall Entropy ---");
                sb.AppendLine($"  Shannon entropy:  {overall:F4} bits/symbol  (max {hMax:F2})");
                sb.AppendLine($"  Normalized:       {normPct:F1}%  — {InterpretBio(normPct, record.Type)}");

                const int barLen = 40;
                var filled = (int)(normPct / 100.0 * barLen);
                sb.AppendLine($"  [{new string('█', filled)}{new string('░', barLen - filled)}] {normPct:F0}%");

                var effectiveWin = windowSize > 0 ? windowSize : AutoWindowSize(signal.Length);
                var effectiveStep = step > 0 ? step : Math.Max(1, effectiveWin / 4);

                sb.AppendLine();
                sb.AppendLine($"--- Sliding Window (window={effectiveWin}, step={effectiveStep}) ---");

                var results = SlidingEntropy.Compute<double>(signal, effectiveWin, effectiveStep);
                if (results.Length == 0)
                {
                    sb.AppendLine("  (Sequence too short for sliding window)");
                    sb.AppendLine();
                    continue;
                }

                if (results.Length <= 40)
                {
                    WriteFullProfile(sb, results, hMax, record);
                }
                else
                {
                    WriteSegmentProfile(sb, results, hMax, signal.Length, record);
                }

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static double ComputeEntropy(double[] signal)
    {
        var counts = new Dictionary<double, int>();
        foreach (var v in signal)
        {
            counts.TryGetValue(v, out var c);
            counts[v] = c + 1;
        }
        var n = (double)signal.Length;
        var entropy = 0.0;
        foreach (var count in counts.Values)
        {
            var p = count / n;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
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

    private static void WriteFullProfile(StringBuilder sb, (long offset, double entropy)[] results, double hMax, SequenceRecord record)
    {
        sb.AppendLine($"  {"Pos",8}  {"H_norm",7}  {"H_raw",8}  Bar");
        sb.AppendLine($"  {"--------",8}  {"-------",7}  {"--------",8}  ---");

        foreach (var (offset, entropy) in results)
        {
            var norm = entropy / hMax;
            var bar = Bar(norm, 30);
            sb.AppendLine($"  {FormatPos((int)offset + 1),8}  {norm * 100,6:F1}%  {entropy,8:F4}  {bar}");
        }

        WriteStats(sb, results, hMax);
    }

    private static void WriteSegmentProfile(StringBuilder sb, (long offset, double entropy)[] results, double hMax, int seqLen, SequenceRecord record)
    {
        var targetSegments = Math.Min(32, Math.Max(8, results.Length / 8));
        var segSize = results.Length / targetSegments;

        sb.AppendLine($"  Showing {targetSegments} segments (of {results.Length} windows):");
        sb.AppendLine($"  {"Start",8}  {"End",8}  {"H_norm",7}  {"StdDev",7}  Bar");
        sb.AppendLine($"  {"--------",8}  {"--------",8}  {"-------",7}  {"-------",7}  ---");

        for (int s = 0; s < targetSegments; s++)
        {
            var start = s * segSize;
            var end = (s == targetSegments - 1) ? results.Length : (s + 1) * segSize;
            var count = end - start;

            var mean = 0.0;
            for (int i = start; i < end; i++) mean += results[i].entropy;
            mean /= count;

            var std = 0.0;
            for (int i = start; i < end; i++) std += (results[i].entropy - mean) * (results[i].entropy - mean);
            std = Math.Sqrt(std / count);

            var normMean = mean / hMax;
            var posStart = (int)results[start].offset + 1;
            var posEnd = Math.Min(seqLen, (int)results[end - 1].offset + 1);

            sb.AppendLine($"  {FormatPos(posStart),8}  {FormatPos(posEnd),8}  {normMean * 100,6:F1}%  {std / hMax * 100,6:F1}%  {Bar(normMean, 30)}");
        }

        WriteStats(sb, results, hMax);
    }

    private static void WriteStats(StringBuilder sb, (long offset, double entropy)[] results, double hMax)
    {
        var avg = results.Average(r => r.entropy);
        var min = results.Min(r => r.entropy);
        var max = results.Max(r => r.entropy);
        sb.AppendLine();
        sb.AppendLine($"  Avg: {avg / hMax * 100:F1}%  Min: {min / hMax * 100:F1}%  Max: {max / hMax * 100:F1}%  (normalized)");
    }

    private static string InterpretBio(double normPct, SequenceType type) => type switch
    {
        SequenceType.Protein => normPct switch
        {
            < 60 => "Low — repetitive or low diversity",
            < 80 => "Moderate — typical for small protein families",
            < 95 => "High — diverse composition",
            _ => "Very high — near-random amino acid usage"
        },
        _ => normPct switch
        {
            < 60 => "Low — repetitive or structured (tandem repeat, poly-A)",
            < 80 => "Moderate — possible coding region with bias",
            < 95 => "High — diverse nucleotide composition",
            _ => "Very high — near-random, no strong bias"
        }
    };

    private static string Bar(double fraction, int width)
    {
        var filled = Math.Clamp((int)(fraction * width), 0, width);
        return new string('█', filled) + new string('░', width - filled);
    }

    private static string FormatPos(int pos) => pos >= 1_000_000 ? $"{pos / 1_000_000.0:F1}M" :
                                                 pos >= 1_000 ? $"{pos / 1_000.0:F1}k" :
                                                 pos.ToString();

    private static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA => "bp",
        SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols",
    };
}
