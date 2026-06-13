using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class RunLengthAnalyzer
{
    public static string Analyze(string filePath, int start = 0, int end = 0, bool cds = false)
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

                var profile = RunLength.Analyze<byte>(record.Sequence);

                sb.AppendLine($"  Total runs:    {profile.TotalRuns:N0}");
                sb.AppendLine($"  Average run:   {profile.AverageRun:F2}");
                sb.AppendLine($"  Max run:       {profile.MaxRun}");
                sb.AppendLine();

                var topSymbols = record.Sequence
                    .GroupBy(b => b)
                    .OrderByDescending(g => g.Count())
                    .Take(10)
                    .ToList();

                if (topSymbols.Count > 0)
                {
                    sb.AppendLine("  Top longest runs:");
                    sb.AppendLine("  Symbol  Position  Length  Context");

                    var seq = record.Sequence;
                    var runEntries = new List<(byte symbol, int runStart, int runLen, string context)>();
                    for (int i = 0; i < seq.Length;)
                    {
                        int runStart = i;
                        byte symbol = seq[i];
                        while (i < seq.Length && seq[i] == symbol) i++;
                        int runLen = i - runStart;

                        if (runLen >= Math.Max(3, profile.AverageRun * 2))
                        {
                            var contextStart = Math.Max(0, runStart - 3);
                            var contextEnd = Math.Min(seq.Length, i + 3);
                            var context = BuildContext(seq, contextStart, contextEnd, runStart, i, record.Type);
                            runEntries.Add((symbol, runStart, runLen, context));
                        }
                    }

                    var topRuns = runEntries.OrderByDescending(r => r.runLen).Take(30).OrderBy(r => r.runStart).ToList();
                    foreach (var entry in topRuns)
                    {
                        var sym = record.Type == SequenceType.Protein
                            ? AminoAcidHelper.GetChar(entry.symbol).ToString()
                            : NucleotideHelper.GetChar(entry.symbol).ToString();
                        sb.AppendLine($"  {sym,-6}  {entry.runStart + 1,8}  {entry.runLen,6}  {entry.context}");
                    }

                    if (runEntries.Count > 30)
                        sb.AppendLine($"  ... and {runEntries.Count - 30} more (use full output for complete list)");
                }

                sb.AppendLine();

                if (profile.RunLengthDistribution.Length > 1)
                {
                    sb.AppendLine("  Run length distribution:");
                    var maxDist = Math.Min(profile.RunLengthDistribution.Length, 20);
                    var maxCount = profile.RunLengthDistribution.Take(maxDist).Max();
                    for (int len = 1; len < maxDist; len++)
                    {
                        var count = profile.RunLengthDistribution[len];
                        if (count == 0) continue;
                        var barLen = maxCount > 0 ? (int)((double)count / maxCount * 30) : 0;
                        sb.AppendLine($"  {len,3}: {count,5}  {new string('█', barLen)}");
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

    private static string BuildContext(ReadOnlySpan<byte> seq, int ctxStart, int ctxEnd, int runStart, int runEnd, SequenceType type)
    {
        var sb = new StringBuilder();
        for (int i = ctxStart; i < ctxEnd; i++)
        {
            if (i == runStart) sb.Append('[');
            sb.Append(type == SequenceType.Protein
                ? AminoAcidHelper.GetChar(seq[i])
                : NucleotideHelper.GetChar(seq[i]));
            if (i == runEnd - 1) sb.Append(']');
        }
        return sb.ToString();
    }
}
