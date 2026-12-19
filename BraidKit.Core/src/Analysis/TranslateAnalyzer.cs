using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class TranslateAnalyzer
{
    public static string Analyze(string filePath, int frame = 0, bool allFrames = false, int start = 0, int end = 0,
        bool cds = false, int table = 0, string? codeFile = null)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;
        if (table > 0 && codeFile is not null)
            return "Error: --table and --code-file are alternatives (numbered NCBI table vs custom variable-length code). Pick one.";

        // --table N override; otherwise each record's own code (e.g. GenBank /transl_table=) is used.
        var forced = table > 0 ? GeneticCode.FromNcbiTable(table) : null;

        VariableCodeTable? varTable = null;
        if (codeFile is not null)
        {
            if (!File.Exists(codeFile))
                return $"Error: code file not found: {codeFile}";
            try
            {
                varTable = VariableCodeTable.Parse(File.ReadAllText(codeFile));
            }
            catch (InvalidOperationException ex)
            {
                return $"Error: {ex.Message}";
            }
        }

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
                sb.AppendLine($"Length: {record.Length:N0}");
                if (varTable is not null) sb.AppendLine(varTable.Describe());
                sb.AppendLine();

                if (varTable is not null)
                {
                    // Variable-length code: consume greedily by longest match within the frame offset.
                    if (allFrames)
                    {
                        for (int f = 0; f < 3; f++)
                            TranslateFrameVariable(sb, record, f, '+', varTable);
                        var rc = NucleotideHelper.GetReverseComplement(record.Sequence);
                        var rcRecord = new SequenceRecord(record.Header, rc, type: record.Type);
                        for (int f = 0; f < 3; f++)
                            TranslateFrameVariable(sb, rcRecord, f, '-', varTable);
                    }
                    else
                    {
                        TranslateFrameVariable(sb, record, frame, '+', varTable);
                    }

                    sb.AppendLine();
                    continue;
                }

                var code = forced ?? record.GeneticCode;

                if (allFrames)
                {
                    for (int f = 0; f < 3; f++)
                        TranslateFrame(sb, record, f, '+', code);

                    var rc = NucleotideHelper.GetReverseComplement(record.Sequence);
                    var rcRecord = new SequenceRecord(record.Header, rc, type: record.Type);
                    for (int f = 0; f < 3; f++)
                        TranslateFrame(sb, rcRecord, f, '-', code);
                }
                else
                {
                    TranslateFrame(sb, record, frame, '+', code);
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

    private static void TranslateFrameVariable(StringBuilder sb, SequenceRecord record, int frame, char strand, VariableCodeTable table)
    {
        var (protein, codons) = table.Translate(record.Sequence, frame);
        if (codons.Count == 0) return;

        int stopCount = 0, metCount = 0, unknownCount = 0;
        foreach (var aa in protein)
        {
            if (aa == (byte)AminoAcid.Stop) stopCount++;
            if (aa == (byte)AminoAcid.Met) metCount++;
            if (aa == (byte)AminoAcid.Unknown) unknownCount++;
        }

        var label = $"Frame {strand}{frame + 1} (variable code)";
        sb.AppendLine($"--- {label} (offset {frame}, {codons.Count} codons) ---");
        sb.AppendLine($"  Met (M): {metCount}  Stop (*): {stopCount}  Unknown (X): {unknownCount}");
        sb.AppendLine();

        var proteinStr = AminoAcidHelper.ToString(protein);
        sb.AppendLine($"  Prot: {string.Join("", proteinStr.Take(20))}{(proteinStr.Length > 20 ? " ..." : "")}");
        sb.AppendLine();

        if (codons.Count <= 60)
        {
            sb.AppendLine("  Full translation:");
            for (int i = 0; i < codons.Count; i++)
            {
                var (cStart, cLen) = codons[i];
                var codonSpan = record.Sequence.AsSpan(Math.Min(cStart, record.Length - 1),
                    Math.Min(cLen, record.Length - cStart));
                var codonStr = NucleotideHelper.ToString(codonSpan, record.Type);
                var aa = AminoAcidHelper.GetChar(protein[i]);
                sb.Append($"  {i + 1,4} @{cStart + 1,5}: {codonStr} → {aa}");
                if (protein[i] == (byte)AminoAcid.Stop) sb.Append(" (stop)");
                if (protein[i] == (byte)AminoAcid.Met) sb.Append(" (start)");
                if (protein[i] == (byte)AminoAcid.Unknown) sb.Append(" (unmatched)");
                sb.AppendLine();
            }
        }

        sb.AppendLine();
    }

    private static void TranslateFrame(StringBuilder sb, SequenceRecord record, int frame, char strand, GeneticCode? code)
    {
        var offset = frame;
        var codonCount = (record.Length - offset) / 3;
        if (codonCount <= 0) return;

        var protein = new byte[codonCount];
        var codons = new string[codonCount];
        int stopCount = 0;
        int metCount = 0;

        for (int i = 0; i < codonCount; i++)
        {
            var idx = offset + i * 3;
            var codonSpan = record.Sequence.AsSpan(idx, 3);
            protein[i] = TranslationTable.TranslateCodon(codonSpan, code);
            codons[i] = NucleotideHelper.ToString(codonSpan, record.Type);

            if (protein[i] == (byte)AminoAcid.Stop) stopCount++;
            if (protein[i] == (byte)AminoAcid.Met) metCount++;
        }

        var label = $"Frame {strand}{frame + 1}";
        sb.AppendLine($"--- {label} (offset {frame}, {codonCount} codons) ---");
        sb.AppendLine($"  Met (M): {metCount}  Stop (*): {stopCount}");
        sb.AppendLine();

        var proteinStr = AminoAcidHelper.ToString(protein);
        sb.AppendLine($"  DNA:  {string.Join(" ", codons.Take(20))}{(codonCount > 20 ? " ..." : "")}");
        sb.AppendLine($"  Prot: {string.Join("", proteinStr.Take(20))}{(proteinStr.Length > 20 ? " ..." : "")}");
        sb.AppendLine();

        if (codonCount <= 60)
        {
            sb.AppendLine("  Full translation:");
            for (int i = 0; i < codonCount; i++)
            {
                var aa = AminoAcidHelper.GetChar(protein[i]);
                sb.Append($"  {i + 1,4}: {codons[i]} → {aa}");
                if (protein[i] == (byte)AminoAcid.Stop) sb.Append(" (stop)");
                if (protein[i] == (byte)AminoAcid.Met) sb.Append(" (start)");
                sb.AppendLine();
            }
        }

        sb.AppendLine();
    }
}
