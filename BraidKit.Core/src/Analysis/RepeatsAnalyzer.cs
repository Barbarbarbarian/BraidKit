using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class RepeatsAnalyzer
{
    public static string Analyze(string filePath, int minLength = 10, int topN = 20, int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Min repeat length: {minLength}");
                sb.AppendLine();

                var data = record.Sequence;
                if (data.Length < 2) { sb.AppendLine("Sequence too short for repeat analysis."); continue; }

                var sa = SuffixArray.Build(data);
                var lcp = LcpArray.Build<byte>(data, sa);

                var repeats = FindMaximalRepeats(data, sa, lcp, minLength);

                if (repeats.Count == 0)
                {
                    sb.AppendLine("No significant repeats found.");
                    sb.AppendLine();
                    continue;
                }

                repeats.Sort((a, b) => b.Occurrences.CompareTo(a.Occurrences));
                var shown = repeats.Take(topN).ToList();

                sb.AppendLine($"  {"#",-3} {"Length",6}  {"Occurrences",11}  {"Total%",7}  Sequence");
                sb.AppendLine($"  {"---",-3} {"------",6}  {"-----------",11}  {"-------",7}  --------");

                for (int i = 0; i < shown.Count; i++)
                {
                    var r = shown[i];
                    var totalBp = (long)r.Length * r.Occurrences;
                    var pct = (double)totalBp / data.Length * 100;
                    var preview = GetPreview(data, r.FirstPos, Math.Min(r.Length, 50), record.Type);
                    var trunc = r.Length > 50 ? "..." : "";
                    sb.AppendLine($"  {i + 1,3} {r.Length,6}  {r.Occurrences,11}  {pct,6:F1}%  {preview}{trunc}");
                }

                var coveredBases = ComputeCoveredBases(repeats, data.Length);
                sb.AppendLine();
                sb.AppendLine($"Total distinct repeats: {repeats.Count}");
                sb.AppendLine($"Unique bases covered:   {coveredBases:N0} ({(double)coveredBases / data.Length * 100:F1}% of sequence)");

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static List<RepeatInfo> FindMaximalRepeats(
        ReadOnlySpan<byte> data, int[] sa, int[] lcp, int minLength)
    {
        var repeats = new List<RepeatInfo>();
        var n = data.Length;
        var seen = new HashSet<int>();

        for (int i = 1; i < n; i++)
        {
            if (lcp[i] < minLength) continue;

            var len = lcp[i];
            var positions = new List<int> { sa[i - 1], sa[i] };

            var j = i + 1;
            while (j < n && lcp[j] >= len)
            {
                positions.Add(sa[j]);
                j++;
            }

            if (len > minLength)
            {
                positions.Sort();
                var groups = GroupNonOverlapping(positions, len);
                if (groups.Count >= 2)
                {
                    var key = HashRepeat(data, positions[0], len);
                    if (seen.Add(key))
                    {
                        repeats.Add(new RepeatInfo(len, groups.Count, positions[0], positions));
                    }
                }
            }

            len = minLength;
            positions = new List<int> { sa[i - 1], sa[i] };
            j = i + 1;
            while (j < n && lcp[j] >= len)
            {
                positions.Add(sa[j]);
                j++;
            }

            positions.Sort();
            var minGroups = GroupNonOverlapping(positions, len);
            if (minGroups.Count >= 2)
            {
                var key = HashRepeat(data, positions[0], len);
                if (seen.Add(key))
                {
                    repeats.Add(new RepeatInfo(len, minGroups.Count, positions[0], positions));
                }
            }
        }

        return repeats;
    }

    private static List<int> GroupNonOverlapping(List<int> positions, int length)
    {
        if (positions.Count < 2) return positions;
        var result = new List<int> { positions[0] };
        for (int i = 1; i < positions.Count; i++)
        {
            if (positions[i] >= result[^1] + length)
                result.Add(positions[i]);
        }
        return result;
    }

    private static int ComputeCoveredBases(List<RepeatInfo> repeats, int seqLen)
    {
        if (seqLen == 0) return 0;
        var covered = new bool[seqLen];
        foreach (var r in repeats)
        {
            var nonOverlap = GroupNonOverlapping(r.AllPositions, r.Length);
            foreach (var pos in nonOverlap)
                for (int i = pos; i < pos + r.Length && i < seqLen; i++)
                    covered[i] = true;
        }
        int count = 0;
        foreach (var b in covered)
            if (b) count++;
        return count;
    }

    private static int HashRepeat(ReadOnlySpan<byte> data, int pos, int len)
    {
        int hash = 17;
        for (int i = pos; i < pos + len && i < data.Length; i++)
            hash = hash * 31 + data[i];
        return hash;
    }

    private static string GetPreview(ReadOnlySpan<byte> data, int pos, int len, SequenceType type)
    {
        var actualLen = Math.Min(len, data.Length - pos);
        var slice = data.Slice(pos, actualLen);
        return type == SequenceType.Protein
            ? AminoAcidHelper.ToString(slice)
            : NucleotideHelper.ToString(slice, type);
    }

    private record RepeatInfo(int Length, int Occurrences, int FirstPos, List<int> AllPositions);
}
