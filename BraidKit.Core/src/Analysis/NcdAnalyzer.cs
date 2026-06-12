using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class NcdAnalyzer
{
    public static string Analyze(string[] filePaths)
    {
        if (filePaths.Length < 2)
            return "At least 2 sequence files required.";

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
                var label = r.Header ?? Path.GetFileNameWithoutExtension(path);
                if (label.Length > 40)
                    label = label[..40] + "...";
                allRecords.Add((label, r.Sequence));
            }

            if (allRecords.Count < 2)
                return "Need at least 2 sequences to compute pairwise distances.";

            var sb = new StringBuilder();
            sb.AppendLine("# Pairwise NCD (Normalized Compression Distance)");
            sb.AppendLine($"  Sequences: {allRecords.Count}");
            sb.AppendLine();

            var sequences = allRecords.Select(r => r.Seq).ToArray();
            var matrix = Ncd.DistanceMatrix<byte>(sequences);

            var labels = allRecords.Select(r => r.Label).ToArray();
            var maxLabel = Math.Max(8, labels.Max(l => l.Length));

            sb.Append("".PadLeft(maxLabel + 2));
            foreach (var label in labels)
                sb.Append($"{Truncate(label, 10),10}  ");
            sb.AppendLine();

            for (int i = 0; i < allRecords.Count; i++)
            {
                sb.Append($"{Truncate(labels[i], maxLabel).PadRight(maxLabel)}  ");
                for (int j = 0; j < allRecords.Count; j++)
                {
                    sb.Append($"{matrix[i, j],10:F4}  ");
                }
                sb.AppendLine();
            }

            sb.AppendLine();
            sb.AppendLine("  0.0 = identical, ~1.0 = unrelated, >1.0 = complementary");

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..(maxLen - 2)] + "..";
}
