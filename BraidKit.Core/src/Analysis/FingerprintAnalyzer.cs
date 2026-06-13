using System.Security.Cryptography;
using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class FingerprintAnalyzer
{
    public static string Analyze(string filePath, int start = 0, int end = 0, bool cds = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                var header = record.Header ?? record.Type.ToString();
                var md5 = ComputeHash(record.Sequence, "MD5");
                var sha256 = ComputeHash(record.Sequence, "SHA256");

                sb.AppendLine($"# {header}");
                sb.AppendLine($"  Length:     {record.Length:N0} {GetTypeLabel(record.Type)}");
                sb.AppendLine($"  Type:       {record.Type}");
                sb.AppendLine($"  MD5:        {md5}");
                sb.AppendLine($"  SHA256:     {sha256}");

                if (record.Type is SequenceType.DNA or SequenceType.RNA)
                {
                    int gc = 0;
                    for (int i = 0; i < record.Length; i++)
                        if (record.Sequence[i] is 2 or 3) gc++;
                    sb.AppendLine($"  GC%:        {(record.Length > 0 ? (double)gc / record.Length * 100 : 0):F2}%");
                }

                var first10 = record.Sequence.AsSpan(0, Math.Min(10, record.Length));
                var last10 = record.Sequence.AsSpan(Math.Max(0, record.Length - 10), Math.Min(10, record.Length));
                var fmtFirst = FormatSeq(first10, record.Type);
                var fmtLast = FormatSeq(last10, record.Type);
                sb.AppendLine($"  Start:      {fmtFirst}");
                sb.AppendLine($"  End:        {fmtLast}");
                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    public static string AnalyzeFromRecord(SequenceRecord record)
    {
        var md5 = ComputeHash(record.Sequence, "MD5");
        var sha256 = ComputeHash(record.Sequence, "SHA256");
        var sb = new StringBuilder();
        sb.AppendLine($"  MD5:    {md5}");
        sb.AppendLine($"  SHA256: {sha256}");
        return sb.ToString();
    }

    private static string ComputeHash(byte[] data, string algorithm)
    {
        byte[] hash = algorithm switch
        {
            "MD5" => MD5.HashData(data),
            "SHA256" => SHA256.HashData(data),
            _ => throw new ArgumentException($"Unsupported hash: {algorithm}"),
        };
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string FormatSeq(ReadOnlySpan<byte> seq, SequenceType type) => type switch
    {
        SequenceType.Protein => AminoAcidHelper.ToString(seq),
        _ => NucleotideHelper.ToString(seq, type),
    };

    private static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA or SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols",
    };
}
