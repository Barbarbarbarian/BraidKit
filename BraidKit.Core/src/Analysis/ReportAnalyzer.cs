using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class ReportAnalyzer
{
    public static string Analyze(string filePath, int start = 0, int end = 0, bool cds = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds).ToList();
            if (records.Count == 0) return "Error: No sequences found.";

            var sb = new StringBuilder();
            var totalLen = records.Sum(r => r.Length);
            var dnaCount = records.Count(r => r.Type is SequenceType.DNA or SequenceType.RNA);
            var protCount = records.Count(r => r.Type is SequenceType.Protein);

            sb.AppendLine("BraidKit Sequence Analysis Report");
            sb.AppendLine($"  Records: {records.Count}  Total: {totalLen:N0}bp  DNA/RNA: {dnaCount}  Protein: {protCount}");
            sb.AppendLine(new string('-', 60));
            sb.AppendLine();

            for (int idx = 0; idx < records.Count; idx++)
            {
                var r = records[idx];
                var shortHeader = (r.Header ?? r.Type.ToString()).Length > 60
                    ? r.Header![..57] + "..."
                    : r.Header ?? r.Type.ToString();
                sb.AppendLine($"[{idx + 1}] {shortHeader}");
                sb.AppendLine($"  Type: {r.Type}  Length: {r.Length:N0} {GetTypeLabel(r.Type)}");

                if (r.Qualities is not null)
                    sb.AppendLine($"  Qual: {r.Qualities.Length:N0} scores");

                sb.AppendLine(SummaryLine(r));
                if (r.Type is SequenceType.DNA or SequenceType.RNA)
                    sb.AppendLine(GcProfileLine(r));
                sb.AppendLine(FingerprintLine(r));
                sb.AppendLine(EntropyLine(r));
                if (r.Type is SequenceType.DNA or SequenceType.RNA)
                {
                    if (r.Length >= 3) sb.AppendLine(CodonLine(r));
                    if (r.Length >= 300) sb.AppendLine(OrfLine(r));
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

    private static string SummaryLine(SequenceRecord record)
    {
        var counts = new int[256];
        foreach (var b in record.Sequence) counts[b]++;

        if (record.Type is SequenceType.DNA or SequenceType.RNA)
        {
            var gc = counts[2] + counts[3];
            var at = counts[0] + counts[1];
            var n = gc + at;
            var total = record.Length;
            var gcPct = n > 0 ? (double)gc / n * 100 : 0;
            return $"  Comp: A={counts[0]:N0} T={counts[1]:N0} G={counts[2]:N0} C={counts[3]:N0} N={total - n:N0}  GC%={gcPct:F1}%";
        }

        // Protein: show amino acid composition (top residues by frequency + percentage).
        var aaCounts = new List<(byte Code, int Count)>();
        for (byte i = 0; i < 20; i++)
        {
            if (counts[i] > 0)
                aaCounts.Add((i, counts[i]));
        }
        aaCounts.Sort((a, b) => b.Count.CompareTo(a.Count));
        var topAa = aaCounts.Take(8)
            .Select(a => $"{AminoAcidHelper.GetChar(a.Code)}({(double)a.Count / record.Length * 100:F1}%)");
        return $"  Comp: {string.Join(" ", topAa)}  | {aaCounts.Count}/20 residues  Length: {record.Length:N0}aa";
    }

    private static string GcProfileLine(SequenceRecord record)
    {
        var len = record.Length;
        var window = Windowing.AutoWindowSize(len);
        var step = window / 2;

        var gcValues = new List<double>();
        for (int i = 0; i + window <= len; i += step)
        {
            var (gc, _, n) = NucleotideHelper.ComputeGc(record.Sequence.AsSpan(i, window));
            if (n > 0) gcValues.Add((double)gc / n * 100);
        }

        if (gcValues.Count == 0) return "";

        var sd = StdDev(gcValues);
        return $"  GC@({window}bp): {gcValues.Min():F1}%/{gcValues.Average():F1}%/{gcValues.Max():F1}%  sd={sd:F1}%  windows={gcValues.Count}";
    }

    private static string FingerprintLine(SequenceRecord record)
    {
        var md5 = ComputeHash(record.Sequence, "MD5");
        var sha256 = ComputeHash(record.Sequence, "SHA256");
        return $"  FP: MD5={md5}  SHA256={sha256}";
    }

    private static string EntropyLine(SequenceRecord record)
    {
        // Composition entropy over the native alphabet (4 nt / 20 aa). Ambiguous / unknown /
        // gap symbols are excluded so normalization by log2(alphabetSize) is meaningful.
        // (Previously DNA used the 2-state GCBias signal normalized by log2(4) — capped at
        // 50% — and RNA/Protein used raw byte codes, which could exceed 100%.)
        int alphabetSize = record.Type == SequenceType.Protein ? 20 : 4;

        var counts = new Dictionary<byte, int>();
        int n = 0;
        foreach (var b in record.Sequence)
        {
            if (b >= alphabetSize) continue;   // skip ambiguous / unknown / gap
            counts.TryGetValue(b, out var c);
            counts[b] = c + 1;
            n++;
        }

        var hMax = Math.Log2(alphabetSize);
        var entropy = 0.0;
        if (n > 0)
            foreach (var count in counts.Values) { var p = (double)count / n; entropy -= p * Math.Log2(p); }
        var norm = entropy / hMax * 100;

        var curve = Sequentia.Analysis.NgramAnalyzer.ConditionalEntropyCurve<byte>(record.Sequence, 4);
        return $"  H={entropy:F4} ({norm:F1}%)  H(1)={curve[0].H:F3}  H(2|1)={curve[1].H:F3}  H(3|2)={curve[2].H:F3}  H(4|3)={curve[3].H:F3}";
    }

    private static string CodonLine(SequenceRecord record)
    {
        var offset = 0;
        var codonCount = (record.Length - offset) / 3;
        var counts = new int[64];
        var totalCodons = 0;

        var bases = new[] { (byte)Nucleotide.A, (byte)Nucleotide.T, (byte)Nucleotide.C, (byte)Nucleotide.G };
        var baseChars = new[] { 'A', 'T', 'C', 'G' };

        for (int i = 0; i < codonCount; i++)
        {
            var idx = offset + i * 3;
            var b0 = record.Sequence[idx];
            var b1 = record.Sequence[idx + 1];
            var b2 = record.Sequence[idx + 2];
            if (b0 > 3 || b1 > 3 || b2 > 3) continue;
            counts[b0 * 16 + b1 * 4 + b2]++;
            totalCodons++;
        }

        if (totalCodons == 0) return "";

        var aaGroups = new Dictionary<byte, List<(string Codon, int Count)>>();
        for (int i = 0; i < 64; i++)
        {
            var b0 = (byte)(i / 16);
            var b1 = (byte)((i / 4) % 4);
            var b2 = (byte)(i % 4);
            var codonSpan = new[] { bases[b0], bases[b1], bases[b2] }.AsSpan();
            var aa = TranslationTable.TranslateCodon(codonSpan);
            var codonStr = $"{baseChars[b0]}{baseChars[b1]}{baseChars[b2]}";
            if (!aaGroups.ContainsKey(aa)) aaGroups[aa] = new List<(string, int)>();
            aaGroups[aa].Add((codonStr, counts[i]));
        }

        var topAa = aaGroups
            .Where(g => g.Key != (byte)AminoAcid.Stop)
            .Select(g => (Aa: g.Key, Codons: g.Value, Total: g.Value.Sum(c => c.Count)))
            .Where(g => g.Total > 0)
            .OrderByDescending(g => g.Total)
            .Take(5);

        var parts = new List<string>();
        foreach (var aa in topAa)
        {
            var groupTotal = aa.Total;
            var aaChar = AminoAcidHelper.GetChar(aa.Aa);
            var top3 = aa.Codons.OrderByDescending(g => g.Count).Take(3);
            var codons = string.Join(" ", top3.Select(g => $"{g.Codon}({(double)g.Count / groupTotal * 100:F0}%)"));
            parts.Add($"{aaChar}({groupTotal}:{codons})");
        }

        return $"  Codon(f0): total={totalCodons}  {string.Join("  ", parts)}";
    }

    private static string OrfLine(SequenceRecord record)
    {
        var minLength = 300;
        var results = OrfAnalyzer.AnalyzeFromRecord(record, minLength);
        if (string.IsNullOrWhiteSpace(results)) return "";

        var lines = results.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return "";

        var totalLine = lines[0].Trim();
        var topOrfs = lines.Skip(1).Take(2).Select(l => l.Trim()).ToList();
        if (topOrfs.Count == 0) return "";

        return $"  ORF: {totalLine} — {string.Join("; ", topOrfs)}";
    }

    private static string ComputeHash(byte[] data, string algorithm)
    {
        byte[] hash = algorithm switch
        {
            "MD5" => System.Security.Cryptography.MD5.HashData(data),
            "SHA256" => System.Security.Cryptography.SHA256.HashData(data),
            _ => throw new ArgumentException($"Unsupported hash: {algorithm}"),
        };
        return Convert.ToHexString(hash).ToLowerInvariant();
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
