using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class KmerAnalyzer
{
    public static string Analyze(string filePath, int maxN = 6, int start = 0, int end = 0, bool cds = false, bool translate = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                if (translate && record.Type is SequenceType.DNA or SequenceType.RNA)
                {
                    sb.AppendLine($"# {record.Header ?? record.Type.ToString()} (translated, frame 0)");
                    var protein = TranslationTable.Translate(record.Sequence);
                    var protRecord = new SequenceRecord(
                        $"{record.Header} [translated]",
                        protein, type: SequenceType.Protein);
                    sb.AppendLine($"Length: {protein.Length:N0} aa");
                    sb.AppendLine();
                    AppendNgramResults(sb, protein, SequenceType.Protein, maxN);
                    sb.AppendLine();
                    sb.AppendLine("--- Conditional Entropy Curve ---");
                    sb.AppendLine("  n   H(n)      ΔH(n)");
                    sb.AppendLine("  --  --------  --------");
                    var pCurve = NgramAnalyzer.ConditionalEntropyCurve<byte>(protein, maxN);
                    var pH = 0.0;
                    for (int n = 1; n <= maxN; n++)
                    {
                        pH += pCurve[n - 1].H;          // cumulative joint entropy H(n) = Σ increments
                        sb.AppendLine($"  {n,2}  {pH,8:F4}  {pCurve[n - 1].H,8:F4}");
                    }
                    sb.AppendLine();
                    continue;
                }

                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0} {GetTypeLabel(record.Type)}");
                sb.AppendLine();

                AppendNgramResults(sb, record.Sequence, record.Type, maxN);

                sb.AppendLine();
                sb.AppendLine("--- Conditional Entropy Curve ---");
                sb.AppendLine("  n   H(n)      ΔH(n)");
                sb.AppendLine("  --  --------  --------");

                var curve = NgramAnalyzer.ConditionalEntropyCurve<byte>(record.Sequence, maxN);
                var h = 0.0;
                for (int n = 1; n <= maxN; n++)
                {
                    h += curve[n - 1].H;                // cumulative joint entropy H(n) = Σ increments
                    sb.AppendLine($"  {n,2}  {h,8:F4}  {curve[n - 1].H,8:F4}");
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
        sb.AppendLine("  n   Entropy    Cond.H   Hapax%   Top10%   Zipf-α   Zipf-R²  Coverage");
        sb.AppendLine("  --  --------   ------   ------   ------   -------   --------  --------");

        var curve = NgramAnalyzer.ConditionalEntropyCurve<byte>(data, maxN);
        for (int n = 1; n <= maxN; n++)
        {
            var profile = NgramAnalyzer.Analyze<byte>(data, n);
            var distinct = CountDistinctKmers(data, n);
            var alphabetSize = type == SequenceType.Protein ? 21 : 4;
            var possible = (long)Math.Pow(alphabetSize, n);
            var covStr = possible > 1000000
                ? $"{distinct}/{possible:N0}"
                : $"{distinct}/{possible}";
            sb.AppendLine($"  {n,2}  {profile.Entropy,8:F4}  {curve[n - 1].H,6:F4}  "
                + $"{profile.HapaxRatio * 100,6:F1}%  {profile.Top10Concentration * 100,6:F1}%  "
                + $"{profile.ZipfAlpha,7:F2}  {profile.ZipfR2,8:F3}  {covStr}");
        }
    }

    private static int CountDistinctKmers(ReadOnlySpan<byte> data, int n)
    {
        var seen = new HashSet<int>();
        for (int i = 0; i <= data.Length - n; i++)
        {
            int hash = 17;
            for (int j = 0; j < n; j++)
                hash = hash * 31 + data[i + j];
            seen.Add(hash);
        }
        return seen.Count;
    }

    private static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA => "bp",
        SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols",
    };
}
