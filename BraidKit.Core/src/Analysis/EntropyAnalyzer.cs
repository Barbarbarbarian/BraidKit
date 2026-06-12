using System.Text;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class EntropyAnalyzer
{
    public static string Analyze(string filePath, int windowSize = 100, int step = 0, string encoding = "raw")
    {
        var records = SequenceReader.Read(filePath);
        var sb = new StringBuilder();

        foreach (var record in records)
        {
            sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
            sb.AppendLine($"Length: {record.Length:N0}");
            sb.AppendLine($"Window: {windowSize}  Step: {(step > 0 ? step : "auto")}");
            sb.AppendLine();

            ReadOnlySpan<byte> seq = record.Sequence;

            if (encoding == "gc" && record.Type == SequenceType.DNA)
            {
                sb.AppendLine("Encoding: GC bias (G/C=1, A/T=0)");
                var signal = record.ToNumeric(NumericEncoding.GCBias);
                WriteEntropyProfile(sb, signal, windowSize, step);
            }
            else
            {
                sb.AppendLine("Encoding: raw symbol");
                var numericEnc = NumericEncoder.Encode(seq, record.Type, NumericEncoding.RawNumeric);
                WriteEntropyProfile(sb, numericEnc, windowSize, step);
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void WriteEntropyProfile(StringBuilder sb, double[] signal, int windowSize, int step)
    {
        var effectiveStep = step > 0 ? step : Math.Max(1, windowSize / 4);

        var results = SlidingEntropy.ComputeAuto<double>(signal, windowSize);
        if (results.Length == 0)
        {
            sb.AppendLine("(Sequence too short for sliding window)");
            return;
        }

        sb.AppendLine("  Pos      Entropy");
        sb.AppendLine("  ------   --------");

        for (int i = 0; i < results.Length; i++)
        {
            var (offset, entropy) = results[i];
            var bar = Bar(entropy / 4.0, 30);
            sb.AppendLine($"  {offset + 1,6}   {entropy,6:F4}  {bar}");
        }

        var avg = results.Average(r => r.entropy);
        var min = results.Min(r => r.entropy);
        var max = results.Max(r => r.entropy);
        sb.AppendLine();
        sb.AppendLine($"  Avg: {avg:F4}  Min: {min:F4}  Max: {max:F4}");
    }

    private static string Bar(double fraction, int width)
    {
        var filled = Math.Clamp((int)(fraction * width), 0, width);
        return new string('█', filled) + new string('░', width - filled);
    }
}
