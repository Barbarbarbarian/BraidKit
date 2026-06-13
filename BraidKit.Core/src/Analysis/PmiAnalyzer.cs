using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class PmiAnalyzer
{
    public static string Analyze(string filePath, int windowSize = 10, string mode = "single", int topN = 20,
        int start = 0, int end = 0, bool cds = false, int bpeVocab = 64)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end, cds);
            var sb = new StringBuilder();

            foreach (var record in records)
            {
                sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
                sb.AppendLine($"Length: {record.Length:N0}  Window: {windowSize}");
                sb.AppendLine();

                if (mode == "bpe")
                {
                    sb.AppendLine("--- BPE-tokenized PMI ---");
                    sb.AppendLine($"  BPE vocab: {bpeVocab}  PMI window: {windowSize}");
                    sb.AppendLine();

                    var bpeResult = BpeTokenizer.Tokenize<byte>(record.Sequence, bpeVocab, false);

                    if (bpeResult.TokenIds.Length < windowSize * 2)
                    {
                        sb.AppendLine("  Too few tokens for PMI analysis. Decrease vocab size or increase sequence length.");
                        sb.AppendLine();
                        continue;
                    }

                    var tokenSpan = bpeResult.TokenIds.AsSpan();
                    var matrix = PmiCalculator.Compute<int>(tokenSpan, windowSize);

                    var vocab = bpeResult.Vocabulary;

                    sb.AppendLine("--- Top positive associations (co-occurring motifs) ---");
                    sb.AppendLine($"  {"Pair",24}  {"PMI",8}");
                    sb.AppendLine($"  {"--------",24}  {"--------",8}");

                    foreach (var (a, b, pmi) in matrix.TopPairs(topN))
                    {
                        var labelA = FormatBpeToken(vocab, a, record.Type);
                        var labelB = FormatBpeToken(vocab, b, record.Type);
                        sb.AppendLine($"  {labelA,10} ↔ {labelB,-11}  {pmi,8:F3}");
                    }

                    sb.AppendLine();
                    sb.AppendLine("--- Top negative associations (avoiding) ---");
                    sb.AppendLine($"  {"Pair",24}  {"PMI",8}");
                    sb.AppendLine($"  {"--------",24}  {"--------",8}");

                    foreach (var (a, b, pmi) in matrix.BottomPairs(topN))
                    {
                        var labelA = FormatBpeToken(vocab, a, record.Type);
                        var labelB = FormatBpeToken(vocab, b, record.Type);
                        sb.AppendLine($"  {labelA,10} ↔ {labelB,-11}  {pmi,8:F3}");
                    }

                    sb.AppendLine();
                    sb.AppendLine($"  Vocabulary size: {matrix.VocabularySize}");
                    sb.AppendLine($"  Total pairs:     {matrix.Entries.Count}");
                }
                else if (mode == "multi")
                {
                    sb.AppendLine("--- Multi-scale PMI ---");
                    sb.AppendLine("  (Using DNA preset: windows 3..16384, step factor 3.0)");
                    sb.AppendLine();

                    var preset = PmiCalculator.DnaSequence;
                    var multi = PmiCalculator.ComputeAuto<byte>(record.Sequence,
                        preset.MinGranularity, preset.MaxSpan, preset.StepFactor);

                    sb.AppendLine("  Scale bindings (stable across scales):");
                    sb.AppendLine($"  {"Pair",8}  {"Mean PMI",9}  {"Stability",9}");
                    sb.AppendLine($"  {"--------",8}  {"---------",9}  {"---------",9}");

                    var core = multi.CoreBindings(topN);
                    foreach (var ((a, b), meanPmi, stability) in core)
                    {
                        sb.AppendLine($"  {FormatSymbol(a, record.Type),4}-{FormatSymbol(b, record.Type),4}  {meanPmi,9:F3}  {stability,9:F3}");
                    }

                    sb.AppendLine();
                    sb.AppendLine($"  Scales analyzed: {string.Join(", ", multi.PerScale.Keys.OrderBy(k => k))}");
                    sb.AppendLine($"  Stable pairs (stability > 0.5): {multi.Stability.Count(kv => kv.Value > 0.5)}");
                }
                else
                {
                    var matrix = PmiCalculator.Compute<byte>(record.Sequence, windowSize);

                    sb.AppendLine("--- Top positive associations (co-occurring) ---");
                    sb.AppendLine($"  {"Pair",8}  {"PMI",8}");
                    sb.AppendLine($"  {"--------",8}  {"--------",8}");

                    foreach (var (a, b, pmi) in matrix.TopPairs(topN))
                    {
                        sb.AppendLine($"  {FormatSymbol(a, record.Type),4}-{FormatSymbol(b, record.Type),4}  {pmi,8:F3}");
                    }

                    sb.AppendLine();
                    sb.AppendLine("--- Top negative associations (avoiding) ---");
                    sb.AppendLine($"  {"Pair",8}  {"PMI",8}");
                    sb.AppendLine($"  {"--------",8}  {"--------",8}");

                    foreach (var (a, b, pmi) in matrix.BottomPairs(topN))
                    {
                        sb.AppendLine($"  {FormatSymbol(a, record.Type),4}-{FormatSymbol(b, record.Type),4}  {pmi,8:F3}");
                    }

                    sb.AppendLine();
                    sb.AppendLine($"  Vocabulary size: {matrix.VocabularySize}");
                    sb.AppendLine($"  Total pairs:     {matrix.Entries.Count}");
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

    private static string FormatBpeToken(List<byte[]> vocab, int tokenId, SequenceType type)
    {
        if (tokenId < 0 || tokenId >= vocab.Count) return $"[{tokenId}]";
        var token = vocab[tokenId];
        if (token.Length == 0) return "ε";
        return type == SequenceType.Protein
            ? AminoAcidHelper.ToString(token)
            : NucleotideHelper.ToString(token, type);
    }

    private static string FormatSymbol(byte val, SequenceType type) => type switch
    {
        SequenceType.Protein => (AminoAcidHelper.IsValid(val) ? AminoAcidHelper.GetChar(val) : '?').ToString(),
        SequenceType.DNA => NucleotideHelper.GetChar(val).ToString(),
        SequenceType.RNA => NucleotideHelper.GetRnaChar(val).ToString(),
        _ => val.ToString(),
    };
}
