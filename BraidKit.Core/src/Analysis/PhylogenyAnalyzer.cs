using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class PhylogenyAnalyzer
{
    public static string Analyze(string[] filePaths, string method = "ncd", int k = 5, string metric = "js")
    {
        var useKmer = method.Equals("kmer", StringComparison.OrdinalIgnoreCase);
        var methodLabel = useKmer ? $"k-mer (k={k}, {metric})" : "NCD";

        if (filePaths.Length < 3)
            return "At least 3 sequence files required to build a phylogenetic tree.";

        foreach (var f in filePaths)
        {
            var err = ErrorResult.ValidateFile(f);
            if (err is not null) return err;
        }

        try
        {
            var allRecords = new List<(string Label, byte[] Seq)>();
            foreach (var path in filePaths)
            {
                var records = SequenceReader.Read(path).ToList();
                if (records.Count == 0)
                    return $"No sequences found in: {path}";
                var r = records[0];
                var label = ExtractLabel(r.Header) ?? Path.GetFileNameWithoutExtension(path);
                allRecords.Add((Sanitize(label), r.Sequence));
            }

            var sequences = allRecords.Select(r => r.Seq).ToArray();
            var labels = allRecords.Select(r => r.Label).ToArray();

            var sb = new StringBuilder();
            sb.AppendLine($"# Phylogenetic Tree (UPGMA on {methodLabel})");
            sb.AppendLine($"  Sequences: {labels.Length}");
            sb.AppendLine();

            var matrix = useKmer
                ? KmerComposition.DistanceMatrix<byte>(sequences, k, metric)
                : Ncd.DistanceMatrix<byte>(sequences);
            var tree = FormatPhylogeny.BuildTree(matrix, labels);
            var newick = FormatPhylogeny.ToNewick(tree);

            sb.AppendLine("--- Newick Format ---");
            sb.AppendLine(newick);   // FormatPhylogeny.ToNewick already terminates with ';'
            sb.AppendLine();

            sb.AppendLine("--- Distance Matrix ---");
            var maxLabel = Math.Max(8, labels.Max(l => l.Length));
            sb.Append("".PadLeft(maxLabel + 2));
            foreach (var label in labels)
                sb.Append($"{Truncate(label, 10),10}  ");
            sb.AppendLine();

            for (int i = 0; i < labels.Length; i++)
            {
                sb.Append($"{Truncate(labels[i], maxLabel).PadRight(maxLabel)}  ");
                for (int j = 0; j < labels.Length; j++)
                    sb.Append($"{matrix[i, j],10:F4}  ");
                sb.AppendLine();
            }

            sb.AppendLine();
            sb.AppendLine("--- Pairwise Distances (sorted) ---");
            var pairs = new List<(int I, int J, double Dist)>();
            for (int i = 0; i < labels.Length; i++)
                for (int j = i + 1; j < labels.Length; j++)
                    pairs.Add((i, j, matrix[i, j]));
            pairs.Sort((a, b) => a.Dist.CompareTo(b.Dist));

            sb.AppendLine($"  {"Pair",30}  {methodLabel,8}");
            sb.AppendLine($"  {"",30}  {"",8}");
            foreach (var (i, j, d) in pairs)
                sb.AppendLine($"  {Truncate(labels[i], 12)} ↔ {Truncate(labels[j], 12),12}  {d,8:F4}");

            sb.AppendLine();
            sb.AppendLine($"Note: {methodLabel} distance is alignment-free and approximate. For publication-grade");
            sb.AppendLine("phylogenetics, use alignment-based methods (maximum likelihood, Bayesian inference).");

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static string? ExtractLabel(string? header)
    {
        if (header is null) return null;
        var space = header.IndexOf(' ');
        return space > 0 ? header[..space] : header;
    }

    private static string Sanitize(string label) =>
        label.Replace(' ', '_').Replace('(', '[').Replace(')', ']').Replace(':', '.');

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..(maxLen - 2)] + "..";
}
