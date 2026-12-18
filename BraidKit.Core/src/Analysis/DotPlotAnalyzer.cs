using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class DotPlotAnalyzer
{
    public static string Analyze(string fileA, string? fileB = null, int windowSize = 100, int stepSize = 50,
        string format = "ascii", int width = 60, int topN = 10, double minSimilarity = 0.5, bool join = false)
    {
        var err = ErrorResult.ValidateFile(fileA);
        if (err is not null) return err;
        if (fileB is not null)
        {
            err = ErrorResult.ValidateFile(fileB);
            if (err is not null) return err;
        }

        try
        {
            var recordsA = SequenceReader.Read(fileA).ToList();
            if (recordsA.Count == 0) return "No sequences found in file A.";

            // Join mode concatenates every record (contigs → one virtual sequence with N spacers)
            // so comparisons can span records; plain mode uses the first record, as always.
            var joinA = join ? JoinedRecords.Join(recordsA) : null;
            var ra = recordsA[0];
            ReadOnlySpan<byte> seqA = joinA?.Sequence ?? ra.Sequence;
            var headerA = joinA is not null
                ? $"{recordsA.Count} records joined ({joinA.SpacerLength}N spacer)"
                : ra.Header ?? "sequence A";

            ReadOnlySpan<byte> seqB;
            string headerB;
            JoinedRecords? joinB = null;

            if (fileB is not null)
            {
                var recordsB = SequenceReader.Read(fileB).ToList();
                if (recordsB.Count == 0) return "No sequences found in file B.";
                joinB = join ? JoinedRecords.Join(recordsB) : null;
                seqB = joinB?.Sequence ?? recordsB[0].Sequence;
                headerB = joinB is not null
                    ? $"{recordsB.Count} records joined ({joinB.SpacerLength}N spacer)"
                    : recordsB[0].Header ?? "sequence B";
            }
            else
            {
                seqB = seqA;
                headerB = joinA is not null ? headerA : (ra.Header ?? "self");
                joinB = joinA; // self-comparison: both sides are the same joined sequence
            }

            var sb = new StringBuilder();
            sb.AppendLine($"# Dot Plot");
            sb.AppendLine($"  A: {headerA} ({seqA.Length:N0} bp)");
            sb.AppendLine($"  B: {headerB} ({seqB.Length:N0} bp)");
            sb.AppendLine($"  Window: {windowSize}  Step: {stepSize}");

            if (format == "pairs")
            {
                AppendPairs(sb, seqA, seqB, fileB is null, windowSize, stepSize, topN, minSimilarity, joinA, joinB);
            }
            else
            {
                // ascii/data materialize the full cell matrix — O(n_w²) memory that overflows int
                // and exhausts RAM somewhere past ~460 kb at fine steps (BK-10). Guard with a
                // friendly message instead of an OverflowException; pairs mode is the scalable path.
                long cells = (long)((seqA.Length + stepSize - 1) / stepSize)
                                * ((seqB.Length + stepSize - 1) / stepSize);
                if (cells > 20_000_000)
                {
                    sb.AppendLine($"Error: {format} format needs the full {cells:N0}-cell matrix — too large.");
                    sb.AppendLine("Increase --step (cell count shrinks quadratically) or use --format pairs, which scales via seed prefilter.");
                    return sb.ToString();
                }

                var result = DotPlot.Compute<byte>(seqA, seqB, windowSize, stepSize);

                if (format == "data")
                {
                    sb.AppendLine();
                    sb.AppendLine($"  {"Row",6}  {"Col",6}  {"PosA",8}  {"PosB",8}  {"Similarity",10}");
                    sb.AppendLine($"  {"------",6}  {"------",6}  {"--------",8}  {"--------",8}  {"----------",10}");
                    foreach (var cell in result.Cells)
                    {
                        var posA = cell.Row * stepSize + 1;
                        var posB = cell.Col * stepSize + 1;
                        sb.AppendLine($"  {cell.Row,6}  {cell.Col,6}  {posA,8}  {posB,8}  {cell.Similarity,10:F4}");
                    }
                }
                else
                {
                    var cols = Math.Min(result.Cols, width);
                    var colStep = result.Cols > cols ? (double)result.Cols / cols : 1;

                    var posLabels = GeneratePositionLabels(seqB.Length, cols, colStep, result, stepSize);

                    sb.Append("".PadLeft(10));
                    for (int c = 0; c < cols; c++)
                        sb.Append(c % 10 == 0 ? "|" : " ");
                    sb.AppendLine();

                    sb.Append("".PadLeft(10));
                    sb.AppendLine(posLabels);

                    var rowStep = result.Rows > width ? (double)result.Rows / width : 1;
                    var displayRows = Math.Min(result.Rows, width);

                    for (int dr = 0; dr < displayRows; dr++)
                    {
                        var r = (int)(dr * rowStep);
                        if (r >= result.Rows) break;
                        var posA = r * stepSize + 1;
                        var posStr = posA >= 10000 ? $"{posA / 1000}k" : posA.ToString();
                        sb.Append($"{posStr,8}  ");

                        for (int c = 0; c < cols; c++)
                        {
                            var actualCol = (int)(c * colStep);
                            if (actualCol >= result.Cols) actualCol = result.Cols - 1;
                            var cell = result.Cells[r * result.Cols + actualCol];
                            sb.Append(CharForSimilarity(cell.Similarity));
                        }
                        sb.AppendLine();
                    }

                    sb.AppendLine();
                    sb.AppendLine("  Legend: ░ <0.25  ▒ 0.25-0.50  ▓ 0.50-0.75  █ 0.75-1.00  (1.0=perfect match)");
                }
            }

            sb.AppendLine();
            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    /// <summary>
    /// Top-N non-overlapping high-similarity window pairs (BK-6): the list form an agent can
    /// consume directly — coordinates + identity — instead of eyeballing an ASCII matrix where a
    /// diverged repeat pair (e.g. a DGR TR/VR at ~0.78) drowns in background scatter. Pairs come
    /// from <see cref="WindowPairFinder"/>'s seed index (BK-10: the brute-force matrix is
    /// O(n_w²) and dies past ~440 kb); for self-comparison the diagonal band and the mirrored
    /// lower triangle are excluded, and join-mode pairs touching an N spacer are dropped (spacers
    /// self-match). Below --min-sim ~0.55 seeds cannot discriminate, so small inputs fall back to
    /// brute force (faint-pair hunting on phage-scale sequences stays possible).
    /// </summary>
    private static void AppendPairs(StringBuilder sb, ReadOnlySpan<byte> seqA, ReadOnlySpan<byte> seqB,
        bool selfComparison, int windowSize, int stepSize, int topN, double minSimilarity,
        JoinedRecords? joinA, JoinedRecords? joinB)
    {
        sb.AppendLine($"  Min similarity: {minSimilarity:F2}  Top: {topN}");
        sb.AppendLine();

        // Join construction: windows inside an N spacer match every other spacer perfectly.
        bool Excluded(int posA, int posB) =>
            joinA?.TouchesSpacer(posA, windowSize) == true || joinB?.TouchesSpacer(posB, windowSize) == true;

        var progress = ProgressWriter.Instance is { } stderr
            ? msg => stderr.WriteLine(msg)
            : (Action<string>?)null;

        List<WindowPair> picked;
        var candidateCapped = false;
        try
        {
            int FullWindows(int len) => len < windowSize ? 0 : (len - windowSize) / stepSize + 1;
            var cells = (double)FullWindows(seqA.Length) * FullWindows(seqB.Length);
            // Below ~0.55 seeds barely discriminate — but small inputs can afford the exact
            // all-pairs scan (4M cells ≈ 0.3 s), so faint-pair hunting stays possible there.
            var bruteFallback = minSimilarity < 0.55 && cells <= 4_000_000;
            if (bruteFallback)
                picked = WindowPairFinder.FindBrute(seqA, seqB, windowSize, stepSize, minSimilarity,
                    topN, selfComparison, Excluded);
            else
                picked = WindowPairFinder.Find(seqA, seqB, windowSize, stepSize, minSimilarity,
                    topN, selfComparison, Excluded, out candidateCapped, progress);
        }
        catch (InvalidOperationException ex)
        {
            sb.AppendLine($"Error: {ex.Message}");
            return;
        }

        if (picked.Count == 0)
        {
            sb.AppendLine($"No window pairs at similarity >= {minSimilarity:F2}. " +
                          "Try lowering it (brute force covers < 0.55 on small inputs), raising it for diverged repeats, or widening the step.");
            return;
        }

        sb.AppendLine($"  {"#",-3} {"PosA",-24} {"PosB",-24} {"Identity",8}");
        sb.AppendLine($"  {"---",-3} {"------------------------",-24} {"------------------------",-24} {"--------",8}");

        for (int i = 0; i < picked.Count; i++)
        {
            var p = picked[i];
            var posA = joinA?.FormatSpan(p.PosA, windowSize) ?? PlainSpan(p.PosA, windowSize);
            var posB = joinB?.FormatSpan(p.PosB, windowSize) ?? PlainSpan(p.PosB, windowSize);
            sb.AppendLine($"  {i + 1,3} {posA,-24} {posB,-24} {p.Similarity,8:F3}");
        }

        if (candidateCapped)
            sb.AppendLine("Note: candidate cap reached — output may be partial (very repetitive input).");
        if (minSimilarity < 0.6)
            sb.AppendLine("Note: seed prefilter sensitivity drops below ~0.6 identity; faint pairs may be missed. " +
                          "For thorough faint-pair search use a smaller region (brute force covers it).");
    }

    private static string PlainSpan(int start0, int length) =>
        $"{start0 + 1:N0}-{start0 + length:N0}";

    private static char CharForSimilarity(double sim) => sim switch
    {
        >= 0.875 => '█',
        >= 0.75 => '▓',
        >= 0.625 => '▓',
        >= 0.5 => '▒',
        >= 0.375 => '▒',
        >= 0.25 => '░',
        >= 0.125 => '░',
        > 0 => '·',
        _ => ' '
    };

    private static string GeneratePositionLabels(int seqLen, int cols, double colStep, DotPlotResult result, int stepSize)
    {
        var sb = new StringBuilder();
        for (int c = 0; c < cols; c++)
        {
            var actualCol = (int)(c * colStep);
            if (actualCol >= result.Cols) actualCol = result.Cols - 1;
            var pos = actualCol * stepSize + 1;
            if (c % 10 == 0)
            {
                var label = pos >= 10000 ? $"{pos / 1000}k" : pos.ToString();
                sb.Append(label.PadRight(10)[..1]);
            }
            else
            {
                sb.Append(' ');
            }
        }
        return sb.ToString();
    }
}
