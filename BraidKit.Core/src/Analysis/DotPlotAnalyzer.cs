using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class DotPlotAnalyzer
{
    public static string Analyze(string fileA, string? fileB = null, int windowSize = 100, int stepSize = 50, string format = "ascii", int width = 60)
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

            var ra = recordsA[0];
            ReadOnlySpan<byte> seqB;
            string headerB;

            if (fileB is not null)
            {
                var recordsB = SequenceReader.Read(fileB).ToList();
                if (recordsB.Count == 0) return "No sequences found in file B.";
                seqB = recordsB[0].Sequence;
                headerB = recordsB[0].Header ?? "sequence B";
            }
            else
            {
                seqB = ra.Sequence;
                headerB = ra.Header ?? "self";
            }

            var sb = new StringBuilder();
            sb.AppendLine($"# Dot Plot");
            sb.AppendLine($"  A: {ra.Header ?? "sequence A"} ({ra.Length:N0} bp)");
            sb.AppendLine($"  B: {headerB} ({seqB.Length:N0} bp)");
            sb.AppendLine($"  Window: {windowSize}  Step: {stepSize}");
            sb.AppendLine();

            var result = DotPlot.Compute<byte>(ra.Sequence, seqB, windowSize, stepSize);

            if (format == "data")
            {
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

            sb.AppendLine();
            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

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
