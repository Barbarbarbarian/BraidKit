using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class PermEntropyAnalyzer
{
    public static string Analyze(string filePath, int maxOrder = 7, int start = 0, int end = 0, bool cds = false)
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

                sb.AppendLine("--- Permutation Entropy (Bandt & Pompe) ---");
                sb.AppendLine($"  {"Order",6}  {"PE",8}  Interpretation");
                sb.AppendLine($"  {"------",6}  {"--------",8}  --------------");

                for (int order = 2; order <= maxOrder; order++)
                {
                    if (record.Length < order + 10) break;
                    var pe = PermutationEntropy.Compute<byte>(record.Sequence, order);
                    var interp = pe switch
                    {
                        > 0.95 => "Nearly random (no local order)",
                        > 0.8 => "Weak structure",
                        > 0.6 => "Moderate structure",
                        > 0.4 => "Strong local order",
                        _ => "Very regular (repetitive or structured)",
                    };
                    sb.AppendLine($"  {order,6}  {pe,8:F4}  {interp}");
                }

                sb.AppendLine();
                sb.AppendLine("  PE = 1.0: random, PE = 0.0: perfectly ordered");
                sb.AppendLine("  Higher orders capture longer-range patterns");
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
