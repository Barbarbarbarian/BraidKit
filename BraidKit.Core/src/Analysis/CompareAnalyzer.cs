using System.Text;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class CompareAnalyzer
{
    public static string Analyze(string fileA, string fileB, int contextSize = 5)
    {
        var recordsA = SequenceReader.Read(fileA).ToList();
        var recordsB = SequenceReader.Read(fileB).ToList();

        if (recordsA.Count == 0 || recordsB.Count == 0)
            return "One or both files contain no sequences.";

        var sb = new StringBuilder();

        var ra = recordsA[0];
        var rb = recordsB[0];

        sb.AppendLine($"# Comparison");
        sb.AppendLine($"  A: {ra.Header ?? "sequence A"} ({ra.Length:N0} {GetTypeLabel(ra.Type)})");
        sb.AppendLine($"  B: {rb.Header ?? "sequence B"} ({rb.Length:N0} {GetTypeLabel(rb.Type)})");
        sb.AppendLine();

        var dist = EditDistance.Levenshtein<byte>(ra.Sequence, rb.Sequence);
        var maxLen = Math.Max(ra.Length, rb.Length);
        var similarity = maxLen > 0 ? (1.0 - (double)dist / maxLen) * 100 : 100.0;

        sb.AppendLine("--- Edit Distance ---");
        sb.AppendLine($"  Levenshtein distance: {dist:N0}");
        sb.AppendLine($"  Sequence lengths:     A={ra.Length:N0}  B={rb.Length:N0}");
        sb.AppendLine($"  Similarity:           {similarity:F1}%");
        sb.AppendLine();

        var diffs = SequenceDiff.FindDifferences<byte>(
            ra.Sequence.AsSpan(0, Math.Min(ra.Length, rb.Length)),
            rb.Sequence.AsSpan(0, Math.Min(ra.Length, rb.Length)));
        if (diffs.Count == 0)
        {
            sb.AppendLine("Sequences are identical.");
            return sb.ToString();
        }

        sb.AppendLine("--- Differences ---");
        sb.AppendLine($"  Total diff regions: {diffs.Count}");
        var totalDiffBp = diffs.Sum(d => d.Length);
        sb.AppendLine($"  Total diff bases:   {totalDiffBp:N0} ({(double)totalDiffBp / Math.Min(ra.Length, rb.Length) * 100:F1}%)");
        sb.AppendLine();

        sb.AppendLine($"  {"Region",14}  {"Length",6}  A → B");
        sb.AppendLine($"  {"--------------",14}  {"------",6}  -----");

        foreach (var diff in diffs)
        {
            var start = (int)diff.Start;
            var len = (int)diff.Length;
            var ctxStart = Math.Max(0, start - contextSize);
            var ctxEnd = Math.Min(ra.Length, start + len + contextSize);

            var beforeA = GetContext(ra.Sequence, ctxStart, start, ra.Type);
            var diffA = GetContext(ra.Sequence, start, len, ra.Type);
            var afterA = GetContext(ra.Sequence, start + len, ctxEnd - start - len, ra.Type);

            var diffB = GetContext(rb.Sequence, start, Math.Min(len, rb.Length - start), rb.Type);

            sb.AppendLine($"  {FormatPos(start + 1),14}  {len,6}  " +
                          $"{beforeA}[{diffA}] → [{diffB}]{afterA}");
        }

        sb.AppendLine();
        return sb.ToString();
    }

    private static string GetContext(ReadOnlySpan<byte> seq, int start, int len, SequenceType type)
    {
        if (start >= seq.Length || len <= 0) return "";
        var actualLen = Math.Min(len, seq.Length - start);
        var slice = seq.Slice(start, actualLen);
        return type == SequenceType.Protein
            ? AminoAcidHelper.ToString(slice)
            : NucleotideHelper.ToString(slice, type);
    }

    private static string FormatPos(int pos) => pos.ToString("N0");

    private static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA => "bp",
        SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols",
    };
}
