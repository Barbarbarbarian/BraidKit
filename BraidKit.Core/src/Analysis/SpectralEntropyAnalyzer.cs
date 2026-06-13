using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class SpectralEntropyAnalyzer
{
    public static string Analyze(string filePath, string encoding = "gc", int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}");
                sb.AppendLine();

                double[] signal;
                if (encoding == "gc" && record.Type == SequenceType.DNA)
                {
                    sb.AppendLine("Encoding: GC bias");
                    signal = record.ToNumeric(NumericEncoding.GCBias);
                }
                else if (encoding == "hydrophobicity" && record.Type == SequenceType.Protein)
                {
                    sb.AppendLine("Encoding: hydrophobicity");
                    signal = record.ToNumeric(NumericEncoding.Hydrophobicity);
                }
                else
                {
                    sb.AppendLine("Encoding: raw symbol values");
                    signal = NumericEncoder.Encode(record.Sequence, record.Type, NumericEncoding.RawNumeric);
                }

                var spectrum = RealFft.Forward(signal);
                var se = RealFft.SpectralEntropy(spectrum);
                var ps = RealFft.PowerSpectrum(spectrum);
                var beta = OneOverF.EstimateBeta(ps);
                var noiseClass = OneOverF.Classify(beta);

                sb.AppendLine("--- Spectral Entropy ---");
                sb.AppendLine($"  Spectral entropy: {se:F4}");
                sb.AppendLine($"  1/f beta:         {beta:F3}");
                sb.AppendLine($"  Noise class:      {noiseClass}");
                sb.AppendLine();

                if (record.Length >= 256)
                {
                    int window = AutoWindowSize(signal.Length);
                    int step = window / 2;
                    var sliding = SpectralEntropyAnalysis.Sliding<byte>(record.Sequence, window, step);

                    if (sliding.Length <= 40)
                    {
                        WriteFullProfile(sb, sliding, step, window);
                    }
                    else
                    {
                        WriteSegmentProfile(sb, sliding, step, window, record.Length);
                    }
                }

                sb.AppendLine();
                sb.AppendLine("  Spectral entropy: low = periodic, high = random");
                sb.AppendLine("  Beta: ~0 white, ~1 pink (structured), ~2 brown (smooth)");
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
        if (seqLen < 512) return 256;
        if (seqLen < 4_000) return 256;
        if (seqLen < 40_000) return 512;
        if (seqLen < 400_000) return 1024;
        return 2048;
    }

    private static void WriteFullProfile(StringBuilder sb, double[] sliding, int step, int window)
    {
        sb.AppendLine($"--- Sliding spectral entropy (window={window}, step={step}) ---");
        sb.AppendLine($"  {"Pos",8}  {"SE",8}  Bar");
        sb.AppendLine($"  {"--------",8}  {"--------",8}  ---");

        for (int i = 0; i < sliding.Length; i++)
        {
            var bar = Bar(sliding[i], 30);
            sb.AppendLine($"  {i * step + 1,8}  {sliding[i],8:F4}  {bar}");
        }
    }

    private static void WriteSegmentProfile(StringBuilder sb, double[] sliding, int step, int window, int seqLen)
    {
        var targetSegments = Math.Min(32, Math.Max(8, sliding.Length / 8));
        var segSize = sliding.Length / targetSegments;

        sb.AppendLine($"--- Sliding spectral entropy (window={window}, {targetSegments} segments of {sliding.Length} windows) ---");
        sb.AppendLine($"  {"Start",8}  {"End",8}  {"SE_avg",8}  {"StdDev",8}  Bar");
        sb.AppendLine($"  {"--------",8}  {"--------",8}  {"--------",8}  {"--------",8}  ---");

        for (int s = 0; s < targetSegments; s++)
        {
            var start = s * segSize;
            var end = (s == targetSegments - 1) ? sliding.Length : (s + 1) * segSize;
            var count = end - start;

            var mean = 0.0;
            for (int i = start; i < end; i++) mean += sliding[i];
            mean /= count;

            var std = 0.0;
            for (int i = start; i < end; i++) std += (sliding[i] - mean) * (sliding[i] - mean);
            std = Math.Sqrt(std / count);

            var posStart = start * step + 1;
            var posEnd = Math.Min(seqLen, (end - 1) * step + 1);

            sb.AppendLine($"  {FormatPos(posStart),8}  {FormatPos(posEnd),8}  {mean,8:F4}  {std,8:F4}  {Bar(mean, 30)}");
        }
    }

    private static string Bar(double value, int width)
    {
        var filled = Math.Clamp((int)(value * width), 0, width);
        return new string('█', filled) + new string('░', width - filled);
    }

    private static string FormatPos(int pos) => pos >= 1_000_000 ? $"{pos / 1_000_000.0:F1}M" :
                                                 pos >= 1_000 ? $"{pos / 1_000.0:F1}k" :
                                                 pos.ToString();
}
