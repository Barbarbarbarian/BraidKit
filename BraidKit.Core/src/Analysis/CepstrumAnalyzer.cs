using System.Text;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class CepstrumAnalyzer
{
    public static string Analyze(string filePath, string encoding = "gc", double threshold = 2.0)
    {
        var records = SequenceReader.Read(filePath);
        var sb = new StringBuilder();

        foreach (var record in records)
        {
            sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
            sb.AppendLine($"Length: {record.Length:N0}  Threshold: {threshold}");
            sb.AppendLine();

            double[] signal;
            if (encoding == "gc" && record.Type == SequenceType.DNA)
            {
                sb.AppendLine("Encoding: GC bias");
                signal = record.ToNumeric(NumericEncoding.GCBias);
            }
            else
            {
                sb.AppendLine("Encoding: raw symbol values");
                signal = NumericEncoder.Encode(record.Sequence, record.Type, NumericEncoding.RawNumeric);
            }

            var cepstrum = Cepstrum.Compute(signal);
            var peaks = Cepstrum.FindPeaks(cepstrum, threshold);

            sb.AppendLine("--- Cepstrum peaks (hidden periodicities in spectrum) ---");
            sb.AppendLine($"  {"Quefrency",10}  {"Amplitude",10}  Interpretation");
            sb.AppendLine($"  {"----------",10}  {"----------",10}  --------------");

            foreach (var (lag, amp) in peaks.Take(10))
            {
                var interp = "";
                if (record.Type is SequenceType.DNA or SequenceType.RNA)
                {
                    if (lag == 3) interp = "→ Codon periodicity (3 bp)";
                    else if (lag is >= 140 and <= 155) interp = "→ Nucleosome repeat (~147 bp)";
                    else if (lag >= 9 && lag <= 11) interp = "→ Possible transcription factor binding site spacing";
                }
                sb.AppendLine($"  {lag,10}  {amp,10:F4}  {interp}");
            }

            if (peaks.Count == 0)
                sb.AppendLine("  (no significant peaks found)");

            sb.AppendLine();
        }

        return sb.ToString();
    }
}
