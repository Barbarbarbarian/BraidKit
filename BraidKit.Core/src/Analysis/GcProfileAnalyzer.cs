using System.Text;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class GcProfileAnalyzer
{
    public static string Analyze(string filePath, int windowSize = 100, int step = 0)
    {
        var records = SequenceReader.Read(filePath);
        var sb = new StringBuilder();

        foreach (var record in records)
        {
            if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
            {
                sb.AppendLine($"# {record.Header}: skipped (not DNA/RNA)");
                continue;
            }

            if (step <= 0) step = windowSize / 2;

            sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
            sb.AppendLine($"Length: {record.Length:N0}  Window: {windowSize}  Step: {step}");
            sb.AppendLine();

            int gc = 0, at = 0, n = 0;
            for (int i = 0; i < record.Length; i++)
            {
                if (record.Sequence[i] < 4)
                {
                    if (record.Sequence[i] is 2 or 3) gc++;
                    else at++;
                    n++;
                }
            }

            var overallGc = n > 0 ? (double)gc / n * 100 : 0;
            sb.AppendLine("--- Summary ---");
            sb.AppendLine($"  GC content:  {overallGc:F2}% ({gc:N0} bp)");
            sb.AppendLine($"  AT content:  {(n > 0 ? (double)at / n * 100 : 0):F2}% ({at:N0} bp)");
            sb.AppendLine($"  N bases:     {record.Length - n} ({(double)(record.Length - n) / record.Length * 100:F2}%)");
            sb.AppendLine();

            sb.AppendLine("--- Sliding Window GC Profile ---");
            sb.AppendLine($"  {"Pos",8}  {"GC%",7}  {"GC",4}  {"AT",4}  Bar");
            sb.AppendLine($"  {"--------",8}  {"-------",7}  {"----",4}  {"----",4}  ---");

            for (int i = 0; i + windowSize <= record.Length; i += step)
            {
                int wgc = 0, wat = 0, wn = 0;
                var slice = record.Sequence.AsSpan(i, windowSize);
                for (int j = 0; j < slice.Length; j++)
                {
                    if (slice[j] < 4)
                    {
                        if (slice[j] is 2 or 3) wgc++;
                        else wat++;
                        wn++;
                    }
                }
                var wGcPct = wn > 0 ? (double)wgc / wn * 100 : 0;
                var barLen = (int)(wGcPct / 100 * 40);
                var bar = new string('█', Math.Max(0, barLen));
                sb.AppendLine($"  {i + 1,8}  {wGcPct,6:F2}%  {wgc,4}  {wat,4}  {bar}");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }
}
