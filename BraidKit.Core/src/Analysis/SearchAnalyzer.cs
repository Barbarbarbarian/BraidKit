using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class SearchAnalyzer
{
    private static readonly byte[][] IupacExpand = BuildIupacExpand();

    public static string Analyze(string filePath, string pattern, bool includeReverse = false, int start = 0, int end = 0, bool cds = false, bool translate = false, int frame = 0, int mismatch = 0)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        if (mismatch < 0)
            return $"Error: --mismatch must be >= 0 (got {mismatch}).";
        if (translate && mismatch > 0)
            return "Error: --mismatch is not supported together with --translate (protein patterns).";

        try
        {
            if (translate)
                return AnalyzeProtein(filePath, pattern, frame, start, end, cds);

            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            var queryBytes = NucleotideHelper.Parse(pattern.ToUpperInvariant());
            var expanded = ExpandPattern(queryBytes);

            foreach (var record in records)
            {
                if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
                {
                    sb.AppendLine($"# {record.Header}: skipped (not DNA/RNA)");
                    continue;
                }

                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Pattern: {pattern}  Length: {queryBytes.Length}" +
                    (mismatch > 0 ? $"  Max mismatches: {mismatch} (wildcard positions never count)" : ""));
                sb.AppendLine($"Include reverse complement: {includeReverse}");
                sb.AppendLine();

                SearchInSequence(sb, record, expanded, queryBytes.Length, pattern, "+", mismatch);

                if (includeReverse)
                {
                    var rcPattern = NucleotideHelper.GetReverseComplement(queryBytes);
                    var rcExpanded = ExpandPattern(rcPattern);
                    var rcStr = NucleotideHelper.ToString(rcPattern, record.Type);
                    SearchInSequence(sb, record, rcExpanded, rcPattern.Length, $"{rcStr} (rev-comp)", "+", mismatch);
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

    private static string AnalyzeProtein(string filePath, string pattern, int frame, int start, int end, bool cds = false)
    {
        var records = SequenceReader.ReadRegion(filePath, start, end, cds);
        var sb = new StringBuilder();

        var queryBytes = AminoAcidHelper.Parse(pattern.ToUpperInvariant());

        foreach (var record in records)
        {
            // Protein input: search directly (no translation needed).
            if (record.Type is SequenceType.Protein)
            {
                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Pattern: {pattern}  (protein direct search)");
                sb.AppendLine();

                SearchInProtein(sb, record.Sequence, queryBytes, pattern, 0);
                sb.AppendLine();
                continue;
            }

            // DNA/RNA input: translate the specified frame, then search.
            if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
            {
                sb.AppendLine($"# {record.Header}: skipped (not DNA/RNA/protein)");
                continue;
            }

            sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
            sb.AppendLine($"Pattern: {pattern}  Frame: +{frame + 1}");
            sb.AppendLine();

            var offset = frame;
            var codonCount = (record.Length - offset) / 3;
            var protein = new byte[codonCount];
            for (int i = 0; i < codonCount; i++)
            {
                var idx = offset + i * 3;
                if (idx + 3 <= record.Length)
                    protein[i] = TranslationTable.TranslateCodon(record.Sequence.AsSpan(idx, 3));
            }

            SearchInProtein(sb, protein, queryBytes, pattern, offset);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>
    /// Search for an amino-acid pattern in a protein byte array, printing matches with context.
    /// aaBaseOffset is added to positions for display (0 for direct protein input;
    /// the DNA frame offset for translated search so NT positions are correct).
    /// </summary>
    private static void SearchInProtein(StringBuilder sb, ReadOnlySpan<byte> protein, byte[] queryBytes, string patternDesc, int aaBaseOffset)
    {
        var hits = new List<int>();
        for (int i = 0; i <= protein.Length - queryBytes.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < queryBytes.Length; j++)
            {
                if (protein[i + j] != queryBytes[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) hits.Add(i);
        }

        var isTranslated = aaBaseOffset > 0 || queryBytes.Length > 0; // translated search shows NT pos
        sb.AppendLine($"--- Protein search ({hits.Count} hits) ---");

        if (hits.Count == 0)
        {
            sb.AppendLine("  No matches found.");
            return;
        }

        if (isTranslated && aaBaseOffset >= 0)
            sb.AppendLine($"  {"AA_Pos",8}  {"NT_Pos",8}  Context");
        else
            sb.AppendLine($"  {"Pos",8}  Context");
        sb.AppendLine($"  {"--------",8}  -------");

        var showHits = hits.Take(50).ToList();
        foreach (var pos in showHits)
        {
            var ctxStart = Math.Max(0, pos - 3);
            var ctxEnd = Math.Min(protein.Length, pos + queryBytes.Length + 3);
            var ctxStr = new StringBuilder();
            for (int i = ctxStart; i < ctxEnd; i++)
            {
                var c = AminoAcidHelper.GetChar(protein[i]);
                ctxStr.Append(c);
            }
            var matchStart = pos - ctxStart;
            var highlight = new string(' ', matchStart) + new string('^', queryBytes.Length);

            if (aaBaseOffset > 0)
            {
                var ntPos = aaBaseOffset + pos * 3 + 1;
                sb.AppendLine($"  {pos + 1,8}  {ntPos,8}  {ctxStr}");
                sb.AppendLine($"  {"",8}  {"",8}  {highlight}");
            }
            else
            {
                sb.AppendLine($"  {pos + 1,8}  {ctxStr}");
                sb.AppendLine($"  {"",8}  {highlight}");
            }
        }

        if (hits.Count > 50)
            sb.AppendLine($"  ... and {hits.Count - 50} more hits");
    }

    private static void SearchInSequence(StringBuilder sb, SequenceRecord record,
        byte[][] expanded, int patternLen, string patternDesc, string strand, int mismatch)
    {
        var hits = new List<int>();
        for (int i = 0; i <= record.Length - patternLen; i++)
        {
            if (MatchesAt(record.Sequence, i, expanded, patternLen, mismatch))
                hits.Add(i);
        }

        sb.AppendLine($"--- Pattern: {patternDesc} ({hits.Count} hits on {strand} strand) ---");

        if (hits.Count == 0)
        {
            sb.AppendLine("  No matches found.");
            return;
        }

        sb.AppendLine($"  {"Pos",8}  Context");
        sb.AppendLine($"  {"--------",8}  -------");

        var showHits = hits.Take(50).ToList();
        foreach (var pos in showHits)
        {
            var ctxStart = Math.Max(0, pos - 5);
            var ctxEnd = Math.Min(record.Length, pos + patternLen + 5);
            var ctx = record.Sequence.AsSpan(ctxStart, ctxEnd - ctxStart);
            var ctxStr = NucleotideHelper.ToString(ctx, record.Type);
            var matchStart = pos - ctxStart;
            var highlight = new string(' ', matchStart) + new string('^', patternLen);
            sb.AppendLine($"  {pos + 1,8}  {ctxStr}");
            sb.AppendLine($"  {"",8}  {highlight}");
        }

        if (hits.Count > 50)
            sb.AppendLine($"  ... and {hits.Count - 50} more hits");
    }

    /// <summary>
    /// Match at one position with a mismatch budget (BK-12). A position counts against the budget
    /// only when the pattern constrains it (a concrete base or IUPAC set) and the sequence base
    /// falls outside that set — wildcard positions that accept anything (N) never count, so
    /// "≤k mismatches" layers on top of IUPAC wildcards rather than fighting them. Early exit
    /// once the budget is exceeded.
    /// </summary>
    private static bool MatchesAt(ReadOnlySpan<byte> seq, int pos, byte[][] expanded, int len, int maxMismatch)
    {
        var mismatches = 0;
        for (int i = 0; i < len; i++)
        {
            if (!expanded[i].Contains(seq[pos + i]))
            {
                mismatches++;
                if (mismatches > maxMismatch)
                    return false;
            }
        }
        return true;
    }

    private static byte[][] ExpandPattern(byte[] pattern)
    {
        var result = new byte[pattern.Length][];
        for (int i = 0; i < pattern.Length; i++)
        {
            var idx = Math.Min(pattern[i], (byte)15);
            result[i] = IupacExpand[idx];
        }
        return result;
    }

    private static byte[][] BuildIupacExpand()
    {
        var map = new byte[16][];
        map[0] = [(byte)Nucleotide.A];
        map[1] = [(byte)Nucleotide.T];
        map[2] = [(byte)Nucleotide.C];
        map[3] = [(byte)Nucleotide.G];
        map[4] = map[0]; // N → expanded at runtime
        map[5] = [(byte)Nucleotide.A, (byte)Nucleotide.G]; // R
        map[6] = [(byte)Nucleotide.C, (byte)Nucleotide.T]; // Y
        map[7] = [(byte)Nucleotide.C, (byte)Nucleotide.G]; // S
        map[8] = [(byte)Nucleotide.A, (byte)Nucleotide.T]; // W
        map[9] = [(byte)Nucleotide.G, (byte)Nucleotide.T]; // K
        map[10] = [(byte)Nucleotide.A, (byte)Nucleotide.C]; // M
        map[11] = [(byte)Nucleotide.C, (byte)Nucleotide.G, (byte)Nucleotide.T]; // B
        map[12] = [(byte)Nucleotide.A, (byte)Nucleotide.G, (byte)Nucleotide.T]; // D
        map[13] = [(byte)Nucleotide.A, (byte)Nucleotide.C, (byte)Nucleotide.T]; // H
        map[14] = [(byte)Nucleotide.A, (byte)Nucleotide.C, (byte)Nucleotide.G]; // V
        map[15] = [(byte)Nucleotide.Gap]; // Gap
        // N = any base
        map[4] = [(byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.C, (byte)Nucleotide.G];
        return map;
    }
}
