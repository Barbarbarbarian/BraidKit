using System.Text;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Analysis;

namespace BraidKit.Core.Analysis;

public static class IocAnalyzer
{
    public static string Analyze(string filePath)
    {
        var records = SequenceReader.Read(filePath);
        var sb = new StringBuilder();

        foreach (var record in records)
        {
            sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
            sb.AppendLine($"Length: {record.Length:N0}");
            sb.AppendLine();

            var ic = IndexOfCoincidence.Compute<byte>(record.Sequence);
            var alphabetSize = record.Type switch
            {
                SequenceType.DNA or SequenceType.RNA => 4,
                SequenceType.Protein => 20,
                _ => record.Sequence.Distinct().Count(),
            };
            var randomIc = 1.0 / alphabetSize;

            sb.AppendLine("--- Index of Coincidence ---");
            sb.AppendLine($"  IC:           {ic:F6}");
            sb.AppendLine($"  Random IC:    {randomIc:F6} (1/{alphabetSize})");
            sb.AppendLine($"  IC / Random:  {ic / randomIc:F2}x");
            sb.AppendLine();

            if (record.Type is SequenceType.DNA or SequenceType.RNA && record.Length >= 30)
            {
                sb.AppendLine("--- Sliding window IC (window=100, step=50) ---");
                sb.AppendLine($"  {"Pos",8}  {"IC",8}  Bar");
                sb.AppendLine($"  {"--------",8}  {"--------",8}  ---");

                int window = Math.Min(100, record.Length / 3);
                int step = window / 2;
                for (int i = 0; i + window <= record.Length; i += step)
                {
                    var slice = record.Sequence.AsSpan(i, window);
                    var windowIc = IndexOfCoincidence.Compute(slice);
                    var barLen = (int)(windowIc / randomIc * 10);
                    var bar = new string('█', Math.Min(barLen, 40));
                    sb.AppendLine($"  {i + 1,8}  {windowIc,8:F4}  {bar}");
                }
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }
}
