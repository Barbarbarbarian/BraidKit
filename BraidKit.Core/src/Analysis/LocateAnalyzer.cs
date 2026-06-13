using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class LocateAnalyzer
{
    private const byte START_CODON = (byte)AminoAcid.Met;
    private const byte STOP_CODON = (byte)AminoAcid.Stop;

    public static string Analyze(string filePath, int aminoAcidPos, int context = 5, int start = 0, int end = 0, bool cds = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
                {
                    sb.AppendLine($"# {record.Header}: skipped (not DNA/RNA)");
                    continue;
                }

                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0}");
                sb.AppendLine();

                var orfResult = FindBestOrf(record.Sequence);
                if (orfResult is null)
                {
                    sb.AppendLine("  No significant ORF found (>= 100bp).");
                    sb.AppendLine();
                    continue;
                }

                var (orfOffset, codonCount) = orfResult.Value;
                var orfStart = orfOffset;
                var orfEnd = orfOffset + codonCount * 3 - 1;

                sb.AppendLine($"  Longest ORF: frame +{(orfOffset % 3) + 1}, nt {orfStart + 1}-{orfEnd + 1} ({codonCount * 3}bp, {codonCount} aa)");
                sb.AppendLine();

                if (aminoAcidPos < 1 || aminoAcidPos > codonCount)
                {
                    sb.AppendLine($"  Requested AA position {aminoAcidPos} out of range (1-{codonCount}).");
                    sb.AppendLine();
                    continue;
                }

                var codonIdx = aminoAcidPos - 1;
                var codonStart = orfOffset + codonIdx * 3;

                var codonSpan = record.Sequence.AsSpan(codonStart, 3);
                var aa = TranslationTable.TranslateCodon(codonSpan);
                var aaChar = AminoAcidHelper.GetChar(aa);
                var codonStr = NucleotideHelper.ToString(codonSpan, record.Type);

                sb.AppendLine($"  AA {aminoAcidPos}: nt {codonStart + 1}-{codonStart + 3}, codon {codonStr} -> {aaChar}");
                sb.AppendLine();

                var ctxFirst = Math.Max(0, codonIdx - context);
                var ctxLast = Math.Min(codonCount - 1, codonIdx + context);

                sb.AppendLine($"  Context (AA {ctxFirst + 1}-{ctxLast + 1}):");
                sb.AppendLine();

                var dnaParts = new List<string>();
                var protParts = new List<string>();

                for (int i = ctxFirst; i <= ctxLast; i++)
                {
                    var ntPos = orfOffset + i * 3;
                    if (ntPos + 3 > record.Length) break;

                    var span = record.Sequence.AsSpan(ntPos, 3);
                    var c = TranslationTable.TranslateCodon(span);
                    var codon = NucleotideHelper.ToString(span, record.Type);
                    var cChar = AminoAcidHelper.GetChar(c);

                    if (i == codonIdx)
                    {
                        dnaParts.Add($"[{codon}]");
                        protParts.Add($"[{cChar}]");
                    }
                    else
                    {
                        dnaParts.Add($" {codon} ");
                        protParts.Add($" {cChar} ");
                    }
                }

                sb.AppendLine($"  DNA:  {string.Join("", dnaParts)}");
                sb.AppendLine($"  Prot: {string.Join("", protParts)}");

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static (int offset, int codonCount)? FindBestOrf(ReadOnlySpan<byte> seq)
    {
        int bestOffset = 0, bestCount = 0;

        for (int frame = 0; frame < 3; frame++)
        {
            var offset = frame;
            var codonCount = (seq.Length - offset) / 3;
            int orfStart = -1;

            for (int i = 0; i < codonCount; i++)
            {
                var idx = offset + i * 3;
                var aa = TranslationTable.TranslateCodon(seq.Slice(idx, 3));

                if (aa == START_CODON && orfStart == -1)
                    orfStart = i;
                else if (aa == STOP_CODON && orfStart != -1)
                {
                    var len = i - orfStart + 1;
                    if (len > bestCount)
                    {
                        bestCount = len;
                        bestOffset = offset + orfStart * 3;
                    }
                    orfStart = -1;
                }
            }

            if (orfStart != -1)
            {
                var len = codonCount - orfStart;
                if (len > bestCount)
                {
                    bestCount = len;
                    bestOffset = offset + orfStart * 3;
                }
            }
        }

        if (bestCount >= 33)
            return (bestOffset, bestCount);
        return null;
    }
}
