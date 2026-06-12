using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class KmerAnalyzer
{
    public static string Analyze(string filePath, int maxN = 6, int start = 0, int end = 0)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0} {GetTypeLabel(record.Type)}");
                sb.AppendLine();

                AppendNgramResults(sb, record.Sequence, record.Type, maxN);

                sb.AppendLine();
                sb.AppendLine("--- Conditional Entropy Curve ---");
                sb.AppendLine("  n   H(n)      ΔH(n)");
                sb.AppendLine("  --  --------  --------");

                var curve = NgramAnalyzer.ConditionalEntropyCurve<byte>(record.Sequence, maxN);
                for (int n = 1; n <= maxN; n++)
                {
                    sb.AppendLine($"  {n,2}  {curve[n - 1].H,8:F4}  {curve[n - 1].H,8:F4}");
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

    private static void AppendNgramResults(StringBuilder sb, ReadOnlySpan<byte> data, SequenceType type, int maxN)
    {
        sb.AppendLine("  n   Entropy    Cond.H   Hapax%   Top10%   Zipf-α   Zipf-R²");
        sb.AppendLine("  --  --------   ------   ------   ------   -------   --------");

        var curve = NgramAnalyzer.ConditionalEntropyCurve<byte>(data, maxN);
        for (int n = 1; n <= maxN; n++)
        {
            var profile = NgramAnalyzer.Analyze<byte>(data, n);
            sb.AppendLine($"  {n,2}  {profile.Entropy,8:F4}  {curve[n - 1].H,6:F4}  "
                + $"{profile.HapaxRatio * 100,6:F1}%  {profile.Top10Concentration * 100,6:F1}%  "
                + $"{profile.ZipfAlpha,7:F2}  {profile.ZipfR2,8:F3}");
        }
    }

    private static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA => "bp",
        SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols",
    };
}
