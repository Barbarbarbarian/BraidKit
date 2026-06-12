using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class PositionGrammarAnalyzer
{
    public static string Analyze(string filePath, int kmerSize = 6, int bins = 10, int topN = 20)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var records = SequenceReader.Read(filePath).ToList();
            var sb = new StringBuilder();

            if (records.Count < 2)
            {
                sb.AppendLine("# Position Grammar Analysis");
                sb.AppendLine("Error: At least 2 sequences required.");
                return sb.ToString();
            }

            var type = records[0].Type;
            sb.AppendLine($"# Position Grammar Analysis");
            sb.AppendLine($"  Sequences: {records.Count}  K-mer size: {kmerSize}  Bins: {bins}");
            sb.AppendLine();

            var kmerDict = new Dictionary<string, int>();
            var idToKmer = new List<string>();
            var tokenSequences = new List<int[]>();

            foreach (var record in records)
            {
                if (record.Length < kmerSize)
                {
                    tokenSequences.Add([]);
                    continue;
                }

                var tokens = new List<int>();
                for (int i = 0; i <= record.Sequence.Length - kmerSize; i++)
                {
                    var kmer = record.Type == SequenceType.Protein
                        ? AminoAcidHelper.ToString(record.Sequence.AsSpan(i, kmerSize))
                        : NucleotideHelper.ToString(record.Sequence.AsSpan(i, kmerSize), record.Type);

                    if (!kmerDict.TryGetValue(kmer, out var id))
                    {
                        id = idToKmer.Count;
                        idToKmer.Add(kmer);
                        kmerDict[kmer] = id;
                    }
                    tokens.Add(id);
                }
                tokenSequences.Add(tokens.ToArray());
            }

            var profile = PositionGrammar.Analyze(tokenSequences, bins);

            sb.AppendLine($"  Total unique k-mers: {idToKmer.Count}");
            sb.AppendLine();

            var filtered = profile.Tokens.Where(t => t.SequencesPresent >= 2).Take(topN).ToList();
            if (filtered.Count == 0)
            {
                sb.AppendLine("No shared position-specific k-mers found (need k-mers present in 2+ sequences).");
                return sb.ToString();
            }

            sb.AppendLine("--- Most position-specific k-mers (lowest entropy, shared across 2+ sequences) ---");
            sb.AppendLine($"  {"#",3}  {"K-mer",10}  {"Occ",6}  {"Seqs",5}  {"PEnt",6}  {"Pos",6}  Histogram");
            sb.AppendLine($"  {"---",3}  {"----------",10}  {"------",6}  {"-----",5}  {"------",6}  {"------",6}  ---------");

            for (int i = 0; i < filtered.Count; i++)
            {
                var t = filtered[i];
                var kmer = t.Token.Length > 0 && t.Token[0] < idToKmer.Count
                    ? idToKmer[t.Token[0]]
                    : "?";
                var maxHist = t.PositionHistogram.Max();
                var bar = new string(t.PositionHistogram.Select(v =>
                    v > maxHist * 0.75 ? '█' :
                    v > maxHist * 0.5 ? '▓' :
                    v > maxHist * 0.25 ? '▒' :
                    v > 0 ? '░' : ' ').ToArray());
                sb.AppendLine($"  {i + 1,3}  {kmer,10}  {t.Occurrences,6}  {t.SequencesPresent,5}  {t.PositionEntropy,6:F3}  {t.PreferredPosition,6:F2}  {bar}");
            }

            sb.AppendLine();
            sb.AppendLine("--- Global position entropy per bin ---");
            sb.AppendLine($"  {"Bin",3}  {"Entropy",8}  Bar");
            sb.AppendLine($"  {"---",3}  {"--------",8}  ---");
            var maxGE = profile.GlobalPositionEntropy.Length > 0
                ? profile.GlobalPositionEntropy.Where(g => !double.IsNaN(g)).DefaultIfEmpty(1).Max()
                : 1;
            if (maxGE == 0) maxGE = 1;
            for (int i = 0; i < profile.GlobalPositionEntropy.Length; i++)
            {
                var ge = profile.GlobalPositionEntropy[i];
                var geStr = double.IsNaN(ge) ? "  N/A" : $"{ge,8:F3}";
                var barLen = double.IsNaN(ge) ? 0 : (int)(ge / maxGE * 30);
                var bar = new string('█', Math.Max(0, barLen));
                var label = i == 0 ? "5'" : i == profile.GlobalPositionEntropy.Length - 1 ? "3'" : "";
                sb.AppendLine($"  {i + 1,3}  {geStr}  {bar} {label}");
            }

            sb.AppendLine();
            sb.AppendLine("  PEnt: position entropy (0 = always same position, max = uniform)");
            sb.AppendLine("  Pos: preferred relative position (0.0 = start, 1.0 = end)");

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }
}
