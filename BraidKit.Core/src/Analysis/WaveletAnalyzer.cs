using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class WaveletAnalyzer
{
    public static string Analyze(string filePath, int levels = 4, string wavelet = "haar", string encoding = "gc", int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Levels: {levels}  Wavelet: {wavelet}");
                sb.AppendLine();

                var kind = wavelet == "db4" ? WaveletKind.Daubechies4 : WaveletKind.Haar;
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

                var maxLevels = (int)Math.Floor(Math.Log2(signal.Length));
                if (levels > maxLevels) levels = maxLevels;

                var decomposition = WaveletTransform.DecomposeMultiLevel(signal, levels, kind);

                sb.AppendLine("--- Multi-level decomposition ---");
                sb.AppendLine($"  {"Level",5}  {"Size",6}  {"Approx μ",9}  {"Approx σ",8}  {"Detail μ",9}  {"Detail σ",8}  {"Energy%",8}");
                sb.AppendLine($"  {"-----",5}  {"------",6}  {"---------",9}  {"--------",8}  {"---------",9}  {"--------",8}  {"-------",8}");

                var totalEnergy = decomposition.Sum(d => d.Detail.Sum(x => x * x) + d.Approx.Sum(x => x * x));
                if (totalEnergy == 0) totalEnergy = 1;

                for (int i = 0; i < decomposition.Count; i++)
                {
                    var (approx, detail) = decomposition[i];
                    var approxMean = approx.Average();
                    var approxStd = Math.Sqrt(approx.Average(x => (x - approxMean) * (x - approxMean)));
                    var detailMean = detail.Average();
                    var detailStd = Math.Sqrt(detail.Average(x => (x - detailMean) * (x - detailMean)));
                    var detailEnergy = detail.Sum(x => x * x) / totalEnergy * 100;

                    sb.AppendLine($"  {i + 1,5}  {approx.Length,6}  {approxMean,9:F4}  {approxStd,8:F4}  {detailMean,9:F4}  {detailStd,8:F4}  {detailEnergy,7:F1}%");
                }

                var finestDetail = decomposition[0].Detail;
                var topTransitions = finestDetail
                    .Select((v, i) => (Pos: i, Val: v))
                    .OrderByDescending(x => Math.Abs(x.Val))
                    .Take(10)
                    .OrderBy(x => x.Pos)
                    .ToList();

                sb.AppendLine();
                sb.AppendLine("--- Top transitions (level 1 detail coefficients) ---");
                sb.AppendLine($"  {"Pos",6}  {"Value",8}  Context");
                sb.AppendLine($"  {"------",6}  {"--------",8}  --------");

                foreach (var (pos, val) in topTransitions)
                {
                    var ctxStart = Math.Max(0, pos * 2 - 5);
                    var ctxEnd = Math.Min(record.Length, pos * 2 + 7);
                    var ctx = record.Sequence.AsSpan(ctxStart, ctxEnd - ctxStart);
                    var ctxStr = record.Type == SequenceType.Protein
                        ? AminoAcidHelper.ToString(ctx)
                        : NucleotideHelper.ToString(ctx, record.Type);
                    sb.AppendLine($"  {pos * 2 + 1,6}  {val,8:F3}  {ctxStr}");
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
