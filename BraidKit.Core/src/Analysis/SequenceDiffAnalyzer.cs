using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class SequenceDiffAnalyzer
{
    /// <summary>
    /// Compare two sequences. By default uses <see cref="AnchorDiff"/> (indel-tolerant anchor
    /// alignment) — the right choice when sequences differ by insertions/deletions (e.g. genomic
    /// indels, where positional comparison collapses after the first gap). Pass
    /// <paramref name="simple"/> = true to fall back to the legacy positional comparison
    /// (<see cref="SequenceDiff.FindDifferences"/>), which is faster and exact for equal-length
    /// sequences with only substitutions.
    /// </summary>
    public static string Analyze(
        string fileA, string? fileB = null, int context = 10,
        int start = 0, int end = 0, bool cds = false, bool translate = false,
        bool simple = false, int minAnchor = 16)
    {
        var err = ErrorResult.ValidateFile(fileA);
        if (err is not null) return err;

        try
        {
            var recordsA = SequenceReader.ReadRegion(fileA, start, end, cds).ToList();
            if (recordsA.Count == 0) return "Error: No sequences in first file.";

            if (fileB is not null)
            {
                err = ErrorResult.ValidateFile(fileB);
                if (err is not null) return err;
            }

            var recordsB = fileB is not null
                ? SequenceReader.ReadRegion(fileB, start, end, cds).ToList()
                : recordsA;

            var sb = new StringBuilder();

            int pairs = Math.Min(recordsA.Count, recordsB.Count);
            for (int p = 0; p < pairs; p++)
            {
                var recA = recordsA[p];
                var recB = recordsB[p];

                var seqA = recA.Sequence;
                var seqB = recB.Sequence;

                sb.AppendLine($"# Pair {p + 1}");

                if (translate)
                {
                    seqA = TranslationTable.Translate(seqA);
                    seqB = TranslationTable.Translate(seqB);
                    sb.AppendLine($"  Protein diff (translated, {seqA.Length}aa vs {seqB.Length}aa)");
                }

                if (simple)
                    FormatSimplePair(sb, recA, recB, seqA, seqB, context, translate);
                else
                    FormatAnchorPair(sb, recA, recB, seqA, seqB, minAnchor, translate);

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    // ---------------- Anchor path (default) ----------------

    private static void FormatAnchorPair(
        StringBuilder sb, SequenceRecord recA, SequenceRecord recB,
        byte[] seqA, byte[] seqB, int minAnchor, bool translate)
    {
        var result = AnchorDiff.Compare<byte>(seqA, seqB, minAnchor);

        sb.AppendLine($"  A: {recA.Header ?? "seq-A"} ({seqA.Length:N0})");
        sb.AppendLine($"  B: {recB.Header ?? "seq-B"} ({seqB.Length:N0})");
        sb.AppendLine();

        if (result.Segments.Count == 1 && result.Segments[0].Type == DiffType.Match
            && result.Segments[0].Length == seqA.Length && result.Segments[0].Length == seqB.Length)
        {
            sb.AppendLine("  Sequences are identical.");
            return;
        }

        var label = translate ? "residues" : "bases";
        var dispType = translate ? SequenceType.Protein : recA.Type;

        sb.AppendLine($"  Overall identity: {result.OverallIdentity * 100:F2}% (over {result.AlignedLength:N0} aligned {label})");
        sb.AppendLine($"  Anchors: {result.AnchorCount:N0}");
        sb.AppendLine($"  Indel {label}: {result.IndelBytes:N0} (inserted + deleted)");
        sb.AppendLine();

        var showSegs = result.Segments.Count <= 50 ? result.Segments : result.Segments.Take(50).ToList();

        sb.AppendLine($"  {"Type",-9}  {"A Range",15}  {"B Range",15}  {"Identity",9}  Detail");
        sb.AppendLine($"  {"----",-9}  {"-------",15}  {"-------",15}  {"--------",9}  ------");

        foreach (var seg in showSegs)
            sb.AppendLine(FormatSegmentLine(seg, seqA, seqB, dispType));

        if (result.Segments.Count > 50)
            sb.AppendLine($"\n  ... and {result.Segments.Count - 50} more segments");
    }

    private static string FormatSegmentLine(DiffSegment seg, byte[] seqA, byte[] seqB, SequenceType type)
    {
        var typeStr = seg.Type switch
        {
            DiffType.Match => "Match",
            DiffType.Replace => "Replace",
            DiffType.Insert => "Insert",
            DiffType.Delete => "Delete",
            _ => seg.Type.ToString(),
        };

        string aRange, bRange, identity, detail;

        // AnchorDiff indices are 0-based; surface them as 1-based biological coordinates.
        if (seg.Type == DiffType.Insert)
        {
            aRange = "—";
            bRange = $"{seg.BStart + 1:N0} - {seg.BEnd + 1:N0}";
            identity = "—";
            detail = $"{seg.Length:N0} inserted";
        }
        else if (seg.Type == DiffType.Delete)
        {
            aRange = $"{seg.AStart + 1:N0} - {seg.AEnd + 1:N0}";
            bRange = "—";
            identity = "—";
            detail = $"{seg.Length:N0} deleted";
        }
        else
        {
            aRange = $"{seg.AStart + 1:N0} - {seg.AEnd + 1:N0}";
            bRange = $"{seg.BStart + 1:N0} - {seg.BEnd + 1:N0}";
            identity = $"{seg.Identity * 100:F1}%";
            detail = seg.Type == DiffType.Replace
                ? $"{seg.Length:N0}, {seg.Mismatches:N0} substitutions"
                : $"{seg.Length:N0}";
        }

        return $"  {typeStr,-9}  {aRange,15}  {bRange,15}  {identity,9}  {detail}";
    }

    // ---------------- Simple path (legacy positional) ----------------

    private static void FormatSimplePair(
        StringBuilder sb, SequenceRecord recA, SequenceRecord recB,
        byte[] seqA, byte[] seqB, int context, bool translate)
    {
        sb.AppendLine($"  A: {recA.Header ?? "seq-A"} ({seqA.Length:N0})");
        sb.AppendLine($"  B: {recB.Header ?? "seq-B"} ({seqB.Length:N0})");

        if (seqA.Length != seqB.Length)
            sb.AppendLine($"  Warning: lengths differ ({seqA.Length} vs {seqB.Length}), comparing up to shorter");

        sb.AppendLine();

        var diffs = SequenceDiff.FindDifferences(seqA, seqB);

        if (diffs.Count == 0)
        {
            sb.AppendLine("  Sequences are identical (over compared region).");
            return;
        }

        var totalDiffBases = diffs.Sum(d => d.Length);
        var compareLen = Math.Min(seqA.Length, seqB.Length);
        var identity = (1.0 - (double)totalDiffBases / compareLen) * 100;

        var label = translate ? "residues" : "bases";
        sb.AppendLine($"  Identity:  {identity:F2}% (positional, no indel tolerance)");
        sb.AppendLine($"  Diff {label}: {totalDiffBases:N0} in {diffs.Count} regions");
        sb.AppendLine();

        var showDiffs = diffs.Count <= 50 ? diffs : diffs.Take(50).ToList();

        var dispType = translate ? SequenceType.Protein : recA.Type;

        sb.AppendLine($"  {"Region",10}  {"Length",6}  Context");
        sb.AppendLine($"  {"------",10}  {"------",6}  -------");

        foreach (var d in showDiffs)
        {
            var startA = (int)d.Start;
            var ctxStart = Math.Max(0, startA - context);
            var ctxEndA = Math.Min(seqA.Length, startA + (int)d.Length + context);
            var ctxEndB = Math.Min(seqB.Length, startA + (int)d.Length + context);

            var ctxA = FormatContext(seqA, ctxStart, startA, (int)d.Length, ctxEndA, dispType);
            var ctxB = FormatContext(seqB, ctxStart, startA, (int)d.Length, ctxEndB, dispType);

            sb.AppendLine($"  {d.Start + 1,10}  {d.Length,6}  ");
            sb.AppendLine($"  {"",10}  {"",6}  A: {ctxA}");
            sb.AppendLine($"  {"",10}  {"",6}  B: {ctxB}");
        }

        if (diffs.Count > 50)
            sb.AppendLine($"\n  ... and {diffs.Count - 50} more regions");
    }

    private static string FormatContext(byte[] seq, int ctxStart, int diffStart, int diffLen, int ctxEnd, SequenceType type)
    {
        var sb = new StringBuilder();
        for (int i = ctxStart; i < ctxEnd; i++)
        {
            var b = seq[i];
            var c = type == SequenceType.Protein
                ? AminoAcidHelper.GetChar(b)
                : NucleotideHelper.GetChar(b);
            sb.Append(i >= diffStart && i < diffStart + diffLen ? $"[{c}]" : c.ToString());
        }
        return sb.ToString();
    }
}
