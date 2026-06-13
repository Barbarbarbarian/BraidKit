using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class CodonUsageAnalyzer
{
    public static string AnalyzeFromRecord(SequenceRecord record, int frame = 0)
    {
        var sb = new StringBuilder();
        var offset = frame;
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

        if (totalCodons == 0) return "  No valid codons.\n";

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

        sb.AppendLine($"  Total codons: {totalCodons}");

        var topAa = aaGroups
            .Where(g => g.Key != (byte)AminoAcid.Stop)
            .OrderByDescending(g => g.Value.Sum(c => c.Count))
            .Take(5);

        foreach (var aa in topAa)
        {
            var group = aa.Value;
            var groupTotal = group.Sum(g => g.Count);
            var aaChar = AminoAcidHelper.GetChar(aa.Key);
            var top3 = group.OrderByDescending(g => g.Count).Take(3);
            var codons = string.Join(", ", top3.Select(g => $"{g.Codon}({(double)g.Count / totalCodons * 100:F1}%)"));
            sb.AppendLine($"  {aaChar}: {groupTotal} ({codons})");
        }

        return sb.ToString();
    }

    public static string Analyze(string filePath, int frame = 0, int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Frame: {frame}");
                sb.AppendLine();

                var offset = frame;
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

                    var ci = b0 * 16 + b1 * 4 + b2;
                    counts[ci]++;
                    totalCodons++;
                }

                if (totalCodons == 0)
                {
                    sb.AppendLine("No valid codons found.");
                    sb.AppendLine();
                    continue;
                }

                var aaGroups = new Dictionary<byte, List<(string Codon, int Count, int Idx)>>();

                for (int i = 0; i < 64; i++)
                {
                    var b0 = (byte)(i / 16);
                    var b1 = (byte)((i / 4) % 4);
                    var b2 = (byte)(i % 4);

                    var codonSpan = new[] { bases[b0], bases[b1], bases[b2] }.AsSpan();
                    var aa = TranslationTable.TranslateCodon(codonSpan);
                    var codonStr = $"{baseChars[b0]}{baseChars[b1]}{baseChars[b2]}";

                    if (!aaGroups.ContainsKey(aa))
                        aaGroups[aa] = new List<(string, int, int)>();
                    aaGroups[aa].Add((codonStr, counts[i], i));
                }

                sb.AppendLine("--- Codon Usage Table ---");
                sb.AppendLine($"  {"AA",3}  {"Codon",5}  {"Count",6}  {"Freq%",7}  {"RSCU",6}");
                sb.AppendLine($"  {"---",3}  {"-----",5}  {"------",6}  {"-------",7}  {"------",6}");

                foreach (var aa in aaGroups.Keys.OrderBy(a => a))
                {
                    var group = aaGroups[aa];
                    var groupTotal = group.Sum(g => g.Count);
                    var aaChar = AminoAcidHelper.IsValid(aa) ? AminoAcidHelper.GetChar(aa) : '?';
                    var label = aa == (byte)AminoAcid.Stop ? "Stop" : aaChar.ToString();

                    foreach (var (codon, count, _) in group.OrderByDescending(g => g.Count))
                    {
                        var freq = totalCodons > 0 ? (double)count / totalCodons * 100 : 0;
                        var rscu = group.Count > 1 && groupTotal > 0
                            ? (double)count * group.Count / groupTotal
                            : (groupTotal > 0 ? 1.0 : 0);
                        sb.AppendLine($"  {label,3}  {codon,5}  {count,6}  {freq,6:F2}%  {rscu,6:F3}");
                    }
                }

                sb.AppendLine();
                sb.AppendLine($"  Total codons: {totalCodons}");
                sb.AppendLine("  RSCU = observed / expected (if uniform). >1 = preferred, <1 = avoided");

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }
}
