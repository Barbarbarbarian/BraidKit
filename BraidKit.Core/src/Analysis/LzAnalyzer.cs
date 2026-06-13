using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

public static class LzAnalyzer
{
    public static string Analyze(string filePath, string mode = "lz78", int topN = 20, int start = 0, int end = 0, bool cds = false)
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
                sb.AppendLine($"Length: {record.Length:N0}  Mode: {mode}");
                sb.AppendLine();

                if (mode == "lz77")
                {
                    var result = LzTokenizer.ParseLz77(record.Sequence);
                    sb.AppendLine("--- LZ77 Analysis ---");
                    sb.AppendLine($"  Total tokens:    {result.TokenCount}");
                    sb.AppendLine($"  Literals:        {result.LiteralCount}");
                    sb.AppendLine($"  Matches:         {result.MatchCount}");
                    sb.AppendLine($"  Match ratio:     {(result.TokenCount > 0 ? (double)result.MatchCount / result.TokenCount : 0):P1}");
                    sb.AppendLine();

                    if (result.MatchCount > 0)
                    {
                        var matchDistances = result.Tokens.Where(t => t.Distance > 0)
                            .GroupBy(t => t.Length).OrderByDescending(g => g.Count()).Take(topN).ToList();

                        sb.AppendLine($"  {"Match len",10}  {"Count",6}  {"Avg dist",9}");
                        sb.AppendLine($"  {"----------",10}  {"------",6}  {"---------",9}");
                        foreach (var g in matchDistances)
                        {
                            var avgDist = g.Average(t => t.Distance);
                            sb.AppendLine($"  {g.Key,10}  {g.Count(),6}  {avgDist,9:F0}");
                        }
                    }

                    sb.AppendLine();
                }
                else
                {
                    var result = LzTokenizer.Parse<byte>(record.Sequence);

                    sb.AppendLine("--- LZ78 Analysis ---");
                    sb.AppendLine($"  Dictionary size: {result.Dictionary.Count}");
                    sb.AppendLine($"  Parse length:    {result.ParseLength}");
                    sb.AppendLine($"  Compress ratio:  {DictionaryAnalysis.CompressRatio(result):F4}");
                    sb.AppendLine($"  Avg phrase depth: {DictionaryAnalysis.AveragePhraseDepth(result):F2}");
                    sb.AppendLine();

                    var phraseFreq = DictionaryAnalysis.PhraseFrequencies(result);
                    var topPhrases = phraseFreq
                        .Select((freq, idx) => (Idx: idx, Freq: freq))
                        .Where(x => x.Freq > 0 && x.Idx > 0)
                        .OrderByDescending(x => x.Freq)
                        .Take(topN)
                        .ToList();

                    sb.AppendLine($"  {"ID",4}  {"Freq",6}  {"Len",3}  Phrase");
                    sb.AppendLine($"  {"----",4}  {"------",6}  {"---",3}  ------");

                    foreach (var (idx, freq) in topPhrases)
                    {
                        var phrase = result.Dictionary[idx];
                        var preview = FormatSequence(phrase, record.Type, 40);
                        var trunc = phrase.Length > 40 ? "..." : "";
                        sb.AppendLine($"  {idx,4}  {freq,6}  {phrase.Length,3}  {preview}{trunc}");
                    }

                    var lenDist = DictionaryAnalysis.PhraseLengthDistribution(result);
                    sb.AppendLine();
                    sb.AppendLine("  Phrase length distribution:");
                    for (int i = 1; i < Math.Min(lenDist.Length, 16); i++)
                    {
                        if (lenDist[i] == 0) continue;
                        var bar = new string('█', Math.Min(lenDist[i], 50));
                        sb.AppendLine($"  {i,3}: {bar} ({lenDist[i]})");
                    }

                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static string FormatSequence(byte[] seq, SequenceType type, int maxLen)
    {
        var len = Math.Min(seq.Length, maxLen);
        var slice = seq.AsSpan(0, len);
        return type == SequenceType.Protein
            ? AminoAcidHelper.ToString(slice)
            : NucleotideHelper.ToString(slice, type);
    }
}
