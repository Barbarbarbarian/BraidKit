using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class OrfAnalyzer
{
    private const byte START_CODON = (byte)AminoAcid.Met;
    private const byte STOP_CODON = (byte)AminoAcid.Stop;

    public static string AnalyzeFromRecord(SequenceRecord record, int minLength = 100)
    {
        var allOrfs = new List<OrfInfo>();
        for (int f = 0; f < 3; f++) FindOrfs(record.Sequence, f, '+', minLength, allOrfs);
        var rc = NucleotideHelper.GetReverseComplement(record.Sequence);
        for (int f = 0; f < 3; f++) FindOrfs(rc, f, '-', minLength, allOrfs);
        allOrfs.Sort((a, b) => b.Length.CompareTo(a.Length));

        if (allOrfs.Count == 0) return "  No ORFs found.\n";

        var sb = new StringBuilder();
        sb.AppendLine($"  Total: {allOrfs.Count} ORFs (≥{minLength}bp)");
        foreach (var orf in allOrfs.Take(5))
        {
            var first5 = orf.Protein.Length >= 5
                ? AminoAcidHelper.ToString(orf.Protein.AsSpan(0, 5))
                : AminoAcidHelper.ToString(orf.Protein);
            sb.AppendLine($"  {orf.Frame} {orf.Start}-{orf.End} ({orf.Length}bp, {orf.Length / 3}aa) {first5}...");
        }
        return sb.ToString();
    }

    public static string Analyze(string filePath, int minLength = 100, int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Min ORF length: {minLength} bp ({minLength / 3} aa)");
                sb.AppendLine();

                var allOrfs = new List<OrfInfo>();

                for (int f = 0; f < 3; f++)
                {
                    FindOrfs(record.Sequence, f, '+', minLength, allOrfs);
                }

                var rc = NucleotideHelper.GetReverseComplement(record.Sequence);
                for (int f = 0; f < 3; f++)
                {
                    FindOrfs(rc, f, '-', minLength, allOrfs);
                }

                allOrfs.Sort((a, b) => b.Length.CompareTo(a.Length));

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
                    var first5 = orf.Protein.Length >= 5
                        ? AminoAcidHelper.ToString(orf.Protein.AsSpan(0, 5))
                        : AminoAcidHelper.ToString(orf.Protein);
                    sb.AppendLine($"  {i + 1,3}  {orf.Frame,7}  {orf.Start,7}  {orf.End,7}  {orf.Length,7}  {orf.Length / 3,7}  {first5}");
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

    private static void FindOrfs(ReadOnlySpan<byte> seq, int frame, char strand, int minLength, List<OrfInfo> results)
    {
        var offset = frame;
        var codonCount = (seq.Length - offset) / 3;

        int orfStart = -1;
        var protein = new List<byte>();   // aa of the current ORF, accumulated during the scan

        for (int i = 0; i < codonCount; i++)
        {
            var idx = offset + i * 3;
            var aa = TranslationTable.TranslateCodon(seq.Slice(idx, 3));

            // Accumulate the current ORF's amino acids as we walk — avoids a second pass
            // calling Translate over the whole ORF span just to recompute the same codons.
            if (orfStart != -1) protein.Add(aa);
            if (aa == START_CODON && orfStart == -1)
            {
                orfStart = i;
                protein.Clear();
                protein.Add(aa);
            }
            else if (aa == STOP_CODON && orfStart != -1)
            {
                var orfLength = (i - orfStart + 1) * 3;
                if (orfLength >= minLength)
                {
                    var posStart = offset + orfStart * 3 + 1;
                    var posEnd = offset + (i + 1) * 3;

                    if (strand == '-')
                    {
                        // seq is the reverse complement. Map an RC 1-based coord p back to a
                        // forward-strand genomic coord (L - p + 1). In RC the start codon (ATG)
                        // sits at the lower coord and the stop codon at the higher one, so under
                        // reversal the stop maps to the lower genomic coord and the ATG to the
                        // higher. Report Start <= End (genomic convention).
                        var fwdAtg = offset + orfStart * 3 + 1;
                        var fwdStop = offset + (i + 1) * 3;
                        posStart = seq.Length - fwdStop + 1;
                        posEnd = seq.Length - fwdAtg + 1;
                    }

                    results.Add(new OrfInfo(
                        Frame: $"{strand}{frame + 1}",
                        Start: posStart,
                        End: posEnd,
                        Length: orfLength,
                        Protein: protein.ToArray()));
                }
                orfStart = -1;
                protein.Clear();
            }
        }

        // Trailing ORF with no in-frame stop (runs to the end of the frame).
        if (orfStart != -1)
        {
            var orfLength = (codonCount - orfStart) * 3;
            if (orfLength >= minLength)
            {
                var posStart = offset + orfStart * 3 + 1;
                var posEnd = offset + codonCount * 3;

                if (strand == '-')
                {
                    // Reverse-strand ORF with no stop codon (runs to the end of the frame). See
                    // the stop-found branch above for the RC -> forward coordinate rationale.
                    var fwdAtg = offset + orfStart * 3 + 1;
                    var fwdStop = offset + codonCount * 3;
                    posStart = seq.Length - fwdStop + 1;
                    posEnd = seq.Length - fwdAtg + 1;
                }

                results.Add(new OrfInfo(
                    Frame: $"{strand}{frame + 1}",
                    Start: posStart,
                    End: posEnd,
                    Length: orfLength,
                    Protein: protein.ToArray()));
            }
        }
    }

    private record OrfInfo(string Frame, int Start, int End, int Length, byte[] Protein);
}
