using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class SequenceDiffAnalyzer
{
    public static string Analyze(string fileA, string? fileB = null, int context = 10, int start = 0, int end = 0, bool cds = false, bool translate = false)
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
                sb.AppendLine($"  A: {recA.Header ?? "seq-A"} ({seqA.Length:N0})");
                sb.AppendLine($"  B: {recB.Header ?? "seq-B"} ({seqB.Length:N0})");

                if (seqA.Length != seqB.Length)
                    sb.AppendLine($"  Warning: lengths differ ({seqA.Length} vs {seqB.Length}), comparing up to shorter");

                sb.AppendLine();

                var diffs = SequenceDiff.FindDifferences(seqA, seqB);

                if (diffs.Count == 0)
                {
                    sb.AppendLine("  Sequences are identical.");
                    sb.AppendLine();
                    continue;
                }

                var totalDiffBases = diffs.Sum(d => d.Length);
                var compareLen = Math.Min(seqA.Length, seqB.Length);
                var identity = (1.0 - (double)totalDiffBases / compareLen) * 100;

                var label = translate ? "residues" : "bases";
                sb.AppendLine($"  Identity:  {identity:F2}%");
                sb.AppendLine($"  Diff {label}: {totalDiffBases:N0} in {diffs.Count} regions");
                sb.AppendLine();

                var showDiffs = diffs.Count <= 50 ? diffs : diffs.Take(50).ToList();

                sb.AppendLine($"  {"Region",10}  {"Length",6}  {"Pos A",8}  {"Pos B",8}  Context");
                sb.AppendLine($"  {"------",10}  {"------",6}  {"------",8}  {"------",8}  -------");

                foreach (var d in showDiffs)
                {
                    var startA = (int)d.Start;
                    var ctxStart = Math.Max(0, startA - context);
                    var ctxEndA = Math.Min(seqA.Length, startA + (int)d.Length + context);
                    var ctxEndB = Math.Min(seqB.Length, startA + (int)d.Length + context);

                    var dispType = translate ? SequenceType.Protein : recA.Type;
                    var ctxA = FormatContext(seqA, ctxStart, startA, (int)d.Length, ctxEndA, dispType);
                    var ctxB = FormatContext(seqB, ctxStart, startA, (int)d.Length, ctxEndB, dispType);

                    sb.AppendLine($"  {d.Start + 1,10}  {d.Length,6}  {d.Start + 1,8}  {d.Start + 1,8}");
                    sb.AppendLine($"  {"",10}  {"",6}  A: {ctxA}");
                    sb.AppendLine($"  {"",10}  {"",6}  B: {ctxB}");
                }

                if (diffs.Count > 50)
                    sb.AppendLine($"\n  ... and {diffs.Count - 50} more regions");

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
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
