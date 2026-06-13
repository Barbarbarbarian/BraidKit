using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class OrfAnalyzer
{
    public static string AnalyzeFromRecord(SequenceRecord record, int minLength = 100)
    {
        var allOrfs = OrfFinder.FindAll(record.Sequence,
            new OrfOptions(MinLengthBp: minLength, RequireStop: false, Strands: StrandSearch.Both, GeneticCode: record.GeneticCode));

        if (allOrfs.Count == 0) return "  No ORFs found.\n";

        var sb = new StringBuilder();
        sb.AppendLine($"  Total: {allOrfs.Count} ORFs (≥{minLength}bp)");
        foreach (var orf in allOrfs.Take(5))
            sb.AppendLine($"  {orf.Strand}{orf.Frame} {orf.Start}-{orf.End} ({orf.LengthBp}bp, {orf.LengthBp / 3}aa) {Preview(orf.Protein)}...");
        return sb.ToString();
    }

    public static string Analyze(string filePath, int minLength = 100, int start = 0, int end = 0, bool cds = false, int table = 0)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        var forced = table > 0 ? GeneticCode.FromNcbiTable(table) : null;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds, forced);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
                {
                    sb.AppendLine($"# {record.Header}: skipped (not DNA/RNA)");
                    continue;
                }

                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0}  Min ORF length: {minLength} bp ({minLength / 3} aa)");
                sb.AppendLine();

                var allOrfs = OrfFinder.FindAll(record.Sequence,
                    new OrfOptions(MinLengthBp: minLength, RequireStop: false, Strands: StrandSearch.Both, GeneticCode: forced ?? record.GeneticCode));

                sb.AppendLine($"Total ORFs found: {allOrfs.Count}");
                sb.AppendLine();

                if (allOrfs.Count == 0)
                {
                    sb.AppendLine("No ORFs meeting the minimum length criteria.");
                    sb.AppendLine();
                    continue;
                }

                sb.AppendLine($"  {"#",3}  {"Frame",7}  {"Start",7}  {"End",7}  {"Length",7}  {"Codons",7}  First 5 aa");
                sb.AppendLine($"  {"---",3}  {"-------",7}  {"-------",7}  {"-------",7}  {"-------",7}  {"-------",7} ----------");

                for (int i = 0; i < allOrfs.Count; i++)
                {
                    var orf = allOrfs[i];
                    sb.AppendLine($"  {i + 1,3}  {$"{orf.Strand}{orf.Frame}",7}  {orf.Start,7}  {orf.End,7}  {orf.LengthBp,7}  {orf.LengthBp / 3,7}  {Preview(orf.Protein)}");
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

    private static string Preview(byte[] protein) => protein.Length >= 5
        ? AminoAcidHelper.ToString(protein.AsSpan(0, 5))
        : AminoAcidHelper.ToString(protein);
}
