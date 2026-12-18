using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class RepeatsAnalyzer
{
    public static string Analyze(string filePath, int minLength = 10, int topN = 20, int start = 0, int end = 0, bool cds = false, bool join = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds).ToList();
            return join ? AnalyzeJoined(records, minLength, topN) : AnalyzePerRecord(records, minLength, topN);
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    /// <summary>
    /// Cross-record repeat detection (BK-5): joins every record with long N spacers and runs the
    /// suffix-array pipeline over the concatenation, so repeats spanning contigs of a draft
    /// assembly become visible. Occurrences are reported mapped back to their source contig and
    /// 1-based local coordinates — the per-record mode cannot express this, which is the point.
    /// </summary>
    private static string AnalyzeJoined(IReadOnlyList<SequenceRecord> records, int minLength, int topN)
    {
        if (records.Count == 0) return "No sequences found.";
        var joined = JoinedRecords.Join(records);

        var sb = new StringBuilder();
        sb.AppendLine($"# Joined repeat analysis ({records.Count} records, {joined.SpacerLength}N spacer)");
        var realLength = joined.Sources.Sum(r => r.Length);
        sb.AppendLine($"Joined length: {joined.Sequence.Length:N0} (sequence: {realLength:N0})  Min repeat length: {minLength}");
        sb.AppendLine();

        var data = joined.Sequence;
        if (data.Length < 2) { sb.AppendLine("Sequence too short for repeat analysis."); return sb.ToString(); }

        var sa = SuffixArray.Build(data);
        var lcp = LcpArray.Build<byte>(data, sa);

        var repeats = FindMaximalRepeats(data, sa, lcp, minLength);

        // Construction artifacts of the join: N-vs-N matching makes every spacer a perfect repeat
        // family, and shared contig-edge k-mers extend into the spacers. Drop any repeat with an
        // occurrence touching a spacer — with a 150N spacer, real repeats have room to live
        // wholly inside their contigs.
        var filtered = repeats.RemoveAll(r => r.AllPositions.Any(p => joined.TouchesSpacer(p, r.Length)));

        if (repeats.Count == 0)
        {
            sb.AppendLine("No significant repeats found.");
            if (filtered > 0) sb.AppendLine($"({filtered} spacer-derived repeat(s) filtered out.)");
            return sb.ToString();
        }

        repeats.Sort((a, b) => b.Occurrences.CompareTo(a.Occurrences));
        var shown = repeats.Take(topN).ToList();

        sb.AppendLine($"  {"#",-3} {"Length",6}  {"Occurrences",11}  {"Total%",7}  {"Positions",-40}  Sequence");
        sb.AppendLine($"  {"---",-3} {"------",6}  {"-----------",11}  {"-------",7}  {"----------------------------------------",40}  --------");

        var type = records[0].Type;
        for (int i = 0; i < shown.Count; i++)
        {
            var r = shown[i];
            var totalBp = (long)r.Length * r.Occurrences;
            var pct = (double)totalBp / realLength * 100;
            var positions = r.AllPositions.Take(4)
                .Select(p => joined.Locate(p) is { } loc ? $"{loc.Name}:{loc.Local1}" : "spacer")
                .ToList();
            var posText = string.Join(", ", positions);
            if (r.AllPositions.Count > 4) posText += $" (+{r.AllPositions.Count - 4} more)";
            var preview = GetPreview(data, r.FirstPos, Math.Min(r.Length, 50), type);
            var trunc = r.Length > 50 ? "..." : "";
            sb.AppendLine($"  {i + 1,3} {r.Length,6}  {r.Occurrences,11}  {pct,6:F1}%  {posText,-40}  {preview}{trunc}");
        }

        var coveredBases = ComputeCoveredBases(repeats, data.Length);
        sb.AppendLine();
        sb.AppendLine($"Total distinct repeats: {repeats.Count}");
        sb.AppendLine($"Unique bases covered:   {coveredBases:N0} ({(double)coveredBases / realLength * 100:F1}% of sequence)");
        if (filtered > 0) sb.AppendLine($"Spacer-derived repeats filtered: {filtered}");

        sb.AppendLine();
        return sb.ToString();
    }

    private static string AnalyzePerRecord(IReadOnlyList<SequenceRecord> records, int minLength, int topN)
    {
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

    private static List<RepeatInfo> FindMaximalRepeats(
        ReadOnlySpan<byte> data, int[] sa, int[] lcp, int minLength)
    {
        var repeats = new List<RepeatInfo>();
        var n = data.Length;
        var seen = new HashSet<(int Pos, int Len)>();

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
                    // A repeat is uniquely identified by its (min start, length) — same tuple
                    // means the same substring — so dedup on the tuple, not a collision-prone
                    // content hash.
                    if (seen.Add((positions[0], len)))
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
                if (seen.Add((positions[0], len)))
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
