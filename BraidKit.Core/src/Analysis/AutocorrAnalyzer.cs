using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class AutocorrAnalyzer
{
    public static string Analyze(string filePath, int maxLag = 50, string encoding = "raw", int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Max Lag: {maxLag}");
                sb.AppendLine();

                double[] signal;
                if (encoding == "gc" && record.Type == SequenceType.DNA)
                {
                    sb.AppendLine("Encoding: GC bias (G/C=1, A/T=0)");
                    signal = record.ToNumeric(NumericEncoding.GCBias);
                }
                else if (encoding == "hydrophobicity" && record.Type == SequenceType.Protein)
                {
                    sb.AppendLine("Encoding: Kyte-Doolittle hydrophobicity");
                    signal = record.ToNumeric(NumericEncoding.Hydrophobicity);
                }
                else
                {
                    sb.AppendLine("Encoding: raw symbol values");
                    signal = NumericEncoder.Encode(record.Sequence, record.Type, NumericEncoding.RawNumeric);
                }

                var result = Autocorrelation.Analyze<double>(signal, maxLag);

                var normFactor = result.Values[0];
                var normalized = new double[result.Values.Length];
                for (int i = 0; i < result.Values.Length; i++)
                    normalized[i] = normFactor != 0 ? result.Values[i] / normFactor : 0;

                sb.AppendLine("  Lag   Value      Z-Score");
                sb.AppendLine("  ----  --------   --------");

                sb.AppendLine($"  {0,4}  {normalized[0],8:F4}  {0,8:F2}");

                for (int i = 1; i < normalized.Length; i++)
                {
                    var peak = result.Peaks.FirstOrDefault(p => p.Lag == i);
                    if (peak is not null)
                        sb.AppendLine($"  {i,4}  {normalized[i],8:F4}  {peak.ZScore,8:F2} ★");
                }

                if (result.Peaks.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Peaks:");
                    foreach (var p in result.Peaks)
                    {
                        var normValue = normFactor != 0 ? p.Value / normFactor : 0;
                    sb.AppendLine($"  Lag {p.Lag}: value={normValue:F4}, z-score={p.ZScore:F2}");
                        if (record.Type is SequenceType.DNA or SequenceType.RNA)
                        {
                            if (p.Lag == 3) sb.AppendLine("    → Codon periodicity (3 bp reading frame)");
                            else if (p.Lag is >= 140 and <= 155) sb.AppendLine("    → Nucleosome repeat (~147 bp)");
                            else if (p.Lag is >= 190 and <= 210) sb.AppendLine("    → Nucleosome + linker (~200 bp)");
                        }
                    }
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
}
