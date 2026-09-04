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
        // Decide the alphabet BEFORE encoding. The nucleotide and amino-acid code spaces
        // are different, and most protein letters (A/C/D/G/H/K/M/N/R/S/T/V/W/Y) are also
        // valid IUPAC nucleotide letters — encoding nucleotide-first scrambles every
        // protein record. Only genuinely ambiguous input (every letter inside the
        // DNA/IUPAC alphabet) stays nucleotide-encoded, exactly as SequenceValidator decides.
        var letters = new List<char>(512);
        foreach (var l in lines)
        {
            var trimmed = l.AsSpan().Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c is ' ' or '\t') continue;
                letters.Add(char.ToUpperInvariant(c));
            }
        }

        var type = SequenceValidator.InferType(letters.ToArray());
        var isProtein = type == SequenceType.Protein;

        var sequence = new byte[letters.Count];
        for (int i = 0; i < letters.Count; i++)
        {
            byte b = isProtein
                ? AminoAcidHelper.FromChar(letters[i])
                : NucleotideHelper.FromChar(letters[i]);
            if (b == byte.MaxValue)
                throw new FormatException($"Invalid character '{letters[i]}' in sequence for header '{header}'");
            sequence[i] = b;
        }

        return new SequenceRecord(header, sequence, type: type);
    }
}
