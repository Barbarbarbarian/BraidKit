using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class ComplementAnalyzer
{
    public static string Analyze(string filePath, bool reverse = true, int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Mode: {(reverse ? "reverse complement" : "complement")}");
                sb.AppendLine();

                if (reverse)
                {
                    var rc = NucleotideHelper.GetReverseComplement(record.Sequence);
                    sb.AppendLine("--- Reverse Complement ---");
                    sb.AppendLine($"> {record.Header ?? "sequence"} (reverse complement)");
                    var rcStr = NucleotideHelper.ToString(rc, record.Type);
                    for (int i = 0; i < rcStr.Length; i += 70)
                    {
                        var len = Math.Min(70, rcStr.Length - i);
                        sb.AppendLine(rcStr.Substring(i, len));
                    }

                    sb.AppendLine();
                    sb.AppendLine("--- Complement mapping ---");
                    sb.AppendLine($"  Original 5': {NucleotideHelper.ToString(record.Sequence[..Math.Min(20, record.Length)], record.Type)}...");
                    sb.AppendLine($"  Complement: {NucleotideHelper.ToString(ComplementOnly(record.Sequence[..Math.Min(20, record.Length)]), record.Type)}...");
                    sb.AppendLine($"  Rev-Comp 5': {NucleotideHelper.ToString(rc[..Math.Min(20, rc.Length)], record.Type)}...");
                }
                else
                {
                    var comp = ComplementOnly(record.Sequence);
                    sb.AppendLine("--- Complement ---");
                    sb.AppendLine($"> {record.Header ?? "sequence"} (complement)");
                    var compStr = NucleotideHelper.ToString(comp, record.Type);
                    for (int i = 0; i < compStr.Length; i += 70)
                        sb.AppendLine(compStr.Substring(i, Math.Min(70, compStr.Length - i)));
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

    private static byte[] ComplementOnly(ReadOnlySpan<byte> seq)
    {
        var result = new byte[seq.Length];
        for (int i = 0; i < seq.Length; i++)
            result[i] = NucleotideHelper.GetComplement(seq[i]);
        return result;
    }
}
