using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class ReportAnalyzer
{
    public static string Analyze(string filePath, int start = 0, int end = 0)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end).ToList();
            if (records.Count == 0) return "Error: No sequences found.";

            var sb = new StringBuilder();

            sb.AppendLine("╔══════════════════════════════════════════════╗");
            sb.AppendLine("║        BraidKit Sequence Analysis Report     ║");
            sb.AppendLine("╚══════════════════════════════════════════════╝");
            sb.AppendLine();

            foreach (var record in records)
            {
                sb.AppendLine($"═ {record.Header ?? record.Type.ToString()} ═");
                sb.AppendLine($"  Type: {record.Type}  Length: {record.Length:N0} {GetTypeLabel(record.Type)}");

                if (record.Qualities is not null)
                    sb.AppendLine($"  Quality scores: {record.Qualities.Length:N0}");

                sb.AppendLine();

                sb.AppendLine(Summary(record));
                sb.AppendLine(GcSummary(record));

                if (record.Type is SequenceType.DNA or SequenceType.RNA)
                {
                    sb.AppendLine(FingerprintSection(record));
                    sb.AppendLine(EntropySection(record));
                    sb.AppendLine(CodonSection(record));
                    sb.AppendLine(OrfSection(record));
                }
                else if (record.Type == SequenceType.Protein)
                {
                    sb.AppendLine(FingerprintSection(record));
                    sb.AppendLine(EntropySection(record));
                }

                sb.AppendLine("═".PadRight(50, '═'));
                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static string Summary(SequenceRecord record)
    {
        var sb = new StringBuilder();
        sb.AppendLine("── Composition ──");

        var counts = new int[256];
        foreach (var b in record.Sequence) counts[b]++;

        if (record.Type is SequenceType.DNA or SequenceType.RNA)
        {
            var gc = counts[2] + counts[3];
            var at = counts[0] + counts[1];
            var n = gc + at;
            var total = record.Length;
            sb.AppendLine($"  A: {counts[0],7:N0} ({(double)counts[0] / total * 100,5:F1}%)");
            sb.AppendLine($"  T: {counts[1],7:N0} ({(double)counts[1] / total * 100,5:F1}%)");
            sb.AppendLine($"  G: {counts[2],7:N0} ({(double)counts[2] / total * 100,5:F1}%)");
            sb.AppendLine($"  C: {counts[3],7:N0} ({(double)counts[3] / total * 100,5:F1}%)");
            sb.AppendLine($"  N: {total - n,7:N0} ({(double)(total - n) / total * 100,5:F1}%)");
            sb.AppendLine($"  GC%: {(n > 0 ? (double)gc / n * 100 : 0):F2}%");
        }
        else
        {
            var distinct = counts.Count(c => c > 0);
            sb.AppendLine($"  Distinct residues: {distinct}/20");
            sb.AppendLine($"  Total length: {record.Length:N0} aa");
        }

        sb.AppendLine();
        return sb.ToString();
    }

    private static string GcSummary(SequenceRecord record)
    {
        if (record.Type is not (SequenceType.DNA or SequenceType.RNA)) return "";

        var sb = new StringBuilder();
        sb.AppendLine("── GC Profile ──");

        var len = record.Length;
        var window = len < 2000 ? 50 : len < 20000 ? 200 : len < 200000 ? 1000 : 5000;
        var step = window / 2;

        var gcValues = new List<double>();
        for (int i = 0; i + window <= len; i += step)
        {
            int gc = 0, n = 0;
            for (int j = i; j < i + window; j++)
            {
                if (record.Sequence[j] < 4)
                {
                    if (record.Sequence[j] is 2 or 3) gc++;
                    n++;
                }
            }
            if (n > 0) gcValues.Add((double)gc / n * 100);
        }

        if (gcValues.Count > 0)
        {
            sb.AppendLine($"  Window: {window}bp  Windows: {gcValues.Count}");
            sb.AppendLine($"  GC min: {gcValues.Min():F1}%  avg: {gcValues.Average():F1}%  max: {gcValues.Max():F1}%");
            sb.AppendLine($"  StdDev: {StdDev(gcValues):F1}%");
        }

        sb.AppendLine();
        return sb.ToString();
    }

    private static string FingerprintSection(SequenceRecord record)
    {
        var sb = new StringBuilder();
        sb.AppendLine("── Fingerprint ──");
        sb.AppendLine(FingerprintAnalyzer.AnalyzeFromRecord(record));
        return sb.ToString();
    }

    private static string EntropySection(SequenceRecord record)
    {
        var sb = new StringBuilder();
        sb.AppendLine("── Entropy ──");

        var signal = record.Type == SequenceType.DNA
            ? record.ToNumeric(NumericEncoding.GCBias)
            : NumericEncoder.Encode(record.Sequence, record.Type, NumericEncoding.RawNumeric);

        var alphabetSize = record.Type == SequenceType.Protein ? 20 : 4;
        var hMax = Math.Log2(alphabetSize);

        var counts = new Dictionary<double, int>();
        foreach (var v in signal) { counts.TryGetValue(v, out var c); counts[v] = c + 1; }
        var n = (double)signal.Length;
        var entropy = 0.0;
        foreach (var count in counts.Values) { var p = count / n; entropy -= p * Math.Log2(p); }

        var norm = entropy / hMax * 100;
        sb.AppendLine($"  Shannon: {entropy:F4} bits/symbol (max {hMax:F2})");
        sb.AppendLine($"  Normalized: {norm:F1}%");

        var curve = Sequentia.Analysis.NgramAnalyzer.ConditionalEntropyCurve<byte>(record.Sequence, 4);
        sb.AppendLine($"  H(1)={curve[0].H:F3}  H(2|1)={curve[1].H:F3}  H(3|2)={curve[2].H:F3}  H(4|3)={curve[3].H:F3}");

        sb.AppendLine();
        return sb.ToString();
    }

    private static string CodonSection(SequenceRecord record)
    {
        if (record.Length < 3) return "";
        return "── Codon Usage (frame 0) ──\n" + CodonUsageAnalyzer.AnalyzeFromRecord(record, 0) + "\n";
    }

    private static string OrfSection(SequenceRecord record)
    {
        if (record.Length < 100) return "";
        var orfOutput = OrfAnalyzer.AnalyzeFromRecord(record, 300);
        if (string.IsNullOrWhiteSpace(orfOutput)) return "";
        return "── Long ORFs (≥300bp) ──\n" + orfOutput + "\n";
    }

    private static double StdDev(List<double> values)
    {
        var avg = values.Average();
        var sum = values.Sum(v => (v - avg) * (v - avg));
        return Math.Sqrt(sum / values.Count);
    }

    private static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA => "bp",
        SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols",
    };
}
