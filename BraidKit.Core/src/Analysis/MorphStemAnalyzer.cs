using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class MorphStemAnalyzer
{
    public static string Analyze(
        string filePath, int vocabSize = 64, int minOccurrence = 3,
        int minStemLength = 2, int topN = 20, int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0} {GetTypeLabel(record.Type)}");
                sb.AppendLine();

                var bpeResult = BpeTokenizer.Tokenize<byte>(record.Sequence, vocabSize, false);

                var tokens = BpeToWords(bpeResult, record.Sequence);
                if (tokens.Count == 0)
                {
                    sb.AppendLine("No tokens for morphological analysis.");
                    sb.AppendLine();
                    continue;
                }

                var morphResult = MorphStem.Discover<byte>(tokens, minOccurrence, minStemLength);

                sb.AppendLine($"BPE vocab size: {vocabSize}  Tokens: {tokens.Count}");
                sb.AppendLine($"Stems found: {morphResult.Stems.Count}  Suffixes: {morphResult.Suffixes.Count}");
                sb.AppendLine();

                if (morphResult.Stems.Count > 0)
                {
                    var topStems = morphResult.Stems
                        .OrderByDescending(s => s.OccurrenceCount)
                        .Take(topN)
                        .ToList();

                    sb.AppendLine($"--- Top {topStems.Count} Stems (conserved motifs) ---");
                    sb.AppendLine($"  {"#",-3} {"Pattern",20}  {"Count",6}  {"Suffixes",8}");
                    sb.AppendLine($"  {"---",-3} {"--------",20}  {"------",6}  {"--------",8}");

                    foreach (var (stem, i) in topStems.Select((s, i) => (s, i)))
                    {
                        var preview = FormatTokens(stem.Pattern, record.Type);
                        sb.AppendLine($"  {i + 1,3} {preview,20}  {stem.OccurrenceCount,6}  {stem.DistinctSuffixes,8}");
                    }
                    sb.AppendLine();
                }

                if (morphResult.Suffixes.Count > 0)
                {
                    var topSuffixes = morphResult.Suffixes
                        .OrderByDescending(s => s.OccurrenceCount)
                        .Take(topN)
                        .ToList();

                    sb.AppendLine($"--- Top {topSuffixes.Count} Suffixes (variable regions) ---");
                    sb.AppendLine($"  {"#",-3} {"Pattern",20}  {"Count",6}");
                    sb.AppendLine($"  {"---",-3} {"--------",20}  {"------",6}");

                    foreach (var (suf, i) in topSuffixes.Select((s, i) => (s, i)))
                    {
                        var preview = FormatTokens(suf.Pattern, record.Type);
                        sb.AppendLine($"  {i + 1,3} {preview,20}  {suf.OccurrenceCount,6}");
                    }
                    sb.AppendLine();
                }

                var decomposed = morphResult.Decomposition.Count(d => d.StemIdx >= 0);
                sb.AppendLine($"Decomposed: {decomposed}/{tokens.Count} tokens ({(double)decomposed / tokens.Count * 100:F1}%)");

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static List<byte[]> BpeToWords<T>(BpeResult<T> bpe, ReadOnlySpan<byte> sequence)
        where T : IEquatable<T>
    {
        var words = new List<byte[]>();
        var pos = 0;
        foreach (var tokenId in bpe.TokenIds)
        {
            var token = bpe.Vocabulary[tokenId];
            var len = token.Length;
            if (pos + len <= sequence.Length)
            {
                var word = sequence.Slice(pos, len).ToArray();
                words.Add(word);
            }
            pos += len;
        }
        return words;
    }

    private static string FormatTokens(byte[] tokens, SequenceType type)
    {
        if (type == SequenceType.Protein)
            return AminoAcidHelper.ToString(tokens);
        return NucleotideHelper.ToString(tokens, type);
    }

    private static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA => "bp",
        SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols",
    };
}
