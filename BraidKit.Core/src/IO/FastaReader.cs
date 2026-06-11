using BraidKit.Core.Sequences;

namespace BraidKit.Core.IO;

public static class FastaReader
{
    public static List<SequenceRecord> Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream);
        return Read(reader).ToList();
    }

    public static IEnumerable<SequenceRecord> Read(TextReader reader)
    {
        string? currentHeader = null;
        var currentLines = new List<string>();

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0)
                continue;

            if (line[0] == '>')
            {
                if (currentHeader != null)
                {
                    yield return BuildRecord(currentHeader, currentLines);
                }
                currentHeader = line.AsSpan(1).Trim().ToString();
                currentLines = [];
            }
            else
            {
                currentLines.Add(line);
            }
        }

        if (currentHeader != null)
        {
            yield return BuildRecord(currentHeader, currentLines);
        }
    }

    private static SequenceRecord BuildRecord(string header, List<string> lines)
    {
        int totalLength = 0;
        foreach (var l in lines)
        {
            var trimmed = l.AsSpan().Trim();
            totalLength += trimmed.Length;
        }

        var sequence = new byte[totalLength];
        int pos = 0;

        bool hasNonNucleotide = false;

        foreach (var l in lines)
        {
            var trimmed = l.AsSpan().Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c is ' ' or '\t') continue;

                byte b = NucleotideHelper.FromChar(c);
                if (b == byte.MaxValue)
                {
                    b = AminoAcidHelper.FromChar(c);
                    if (b != byte.MaxValue)
                        hasNonNucleotide = true;
                    else
                        throw new FormatException($"Invalid character '{c}' in sequence for header '{header}'");
                }
                sequence[pos++] = b;
            }
        }

        var type = hasNonNucleotide ? SequenceType.Protein
            : SequenceValidator.InferType(sequence);

        return new SequenceRecord(header, sequence, type: type);
    }
}
