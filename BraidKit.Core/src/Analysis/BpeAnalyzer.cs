using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class BpeAnalyzer
{
    public static string Analyze(string filePath, int vocabSize = 64, int topN = 20, int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Vocab size: {vocabSize}");
                sb.AppendLine();

                var result = BpeTokenizer.Tokenize<byte>(record.Sequence, vocabSize);

                sb.AppendLine("--- Vocabulary (merged tokens) ---");
                sb.AppendLine($"  Base symbols: {result.Vocabulary.Count - result.TokenIds.Distinct().Count()}");
                sb.AppendLine($"  Total vocab:  {result.Vocabulary.Count}");
                sb.AppendLine($"  Token count:  {result.TokenIds.Length}");
                sb.AppendLine();

                var tokenFreq = new Dictionary<int, int>();
                foreach (var id in result.TokenIds)
                {
                    tokenFreq.TryGetValue(id, out var c);
                    tokenFreq[id] = c + 1;
                }

                var sorted = tokenFreq.OrderByDescending(kv => kv.Value).Take(topN).ToList();

                sb.AppendLine($"  {"ID",4}  {"Freq",6}  {"Len",3}  Sequence");
                sb.AppendLine($"  {"----",4}  {"------",6}  {"---",3}  --------");

                foreach (var (id, freq) in sorted)
                {
                    var token = result.Vocabulary[id];
                    var preview = FormatToken(token, record.Type, 40);
                    var trunc = token.Length > 40 ? "..." : "";
                    sb.AppendLine($"  {id,4}  {freq,6}  {token.Length,3}  {preview}{trunc}");
                }

                var mergedTokens = result.Vocabulary.Where((_, i) => i >= 4).ToList();
                if (mergedTokens.Count > 0)
                {
                    var tokenArrays = result.Vocabulary
                        .Where((_, i) => tokenFreq.ContainsKey(i) && tokenFreq[i] >= 2)
                        .OrderByDescending(t => t.Length)
                        .Take(topN)
                        .ToList();

                    if (tokenArrays.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("--- Longest frequent tokens (conserved motifs) ---");
                        sb.AppendLine($"  {"Length",6}  Freq  Sequence");
                        sb.AppendLine($"  {"------",6}  ----  --------");

                        foreach (var token in tokenArrays)
                        {
                            var id = result.Vocabulary.IndexOf(token);
                            var freq = tokenFreq.GetValueOrDefault(id, 0);
                            if (freq < 2) continue;
                            var preview = FormatToken(token, record.Type, 50);
                            var trunc = token.Length > 50 ? "..." : "";
                            sb.AppendLine($"  {token.Length,6}  {freq,4}  {preview}{trunc}");
                        }
                    }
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

    private static string FormatToken(byte[] token, SequenceType type, int maxLen)
    {
        var len = Math.Min(token.Length, maxLen);
        var slice = token.AsSpan(0, len);
        return type == SequenceType.Protein
            ? AminoAcidHelper.ToString(slice)
            : NucleotideHelper.ToString(slice, type);
    }
}
