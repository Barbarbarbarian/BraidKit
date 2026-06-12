using System.Text;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class SpectralEntropyAnalyzer
{
    public static string Analyze(string filePath, string encoding = "gc")
    {
        var records = SequenceReader.Read(filePath);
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
                int window = Math.Min(256, record.Length / 4);
                int step = window / 2;
                var sliding = SpectralEntropyAnalysis.Sliding<byte>(record.Sequence, window, step);

                sb.AppendLine($"--- Sliding spectral entropy (window={window}) ---");
                sb.AppendLine($"  {"Pos",8}  {"SE",8}  Bar");
                sb.AppendLine($"  {"--------",8}  {"--------",8}  ---");

                for (int i = 0; i < sliding.Length; i++)
                {
                    var barLen = (int)(sliding[i] * 30);
                    var bar = new string('█', Math.Min(barLen, 30));
                    sb.AppendLine($"  {i * step + 1,8}  {sliding[i],8:F4}  {bar}");
                }
            }

            sb.AppendLine();
            sb.AppendLine("  Spectral entropy: low = periodic, high = random");
            sb.AppendLine("  Beta: ~0 white, ~1 pink (structured), ~2 brown (smooth)");
            sb.AppendLine();
        }

        return sb.ToString();
    }
}
