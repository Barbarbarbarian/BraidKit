using BraidKit.Core.Sequences;

namespace BraidKit.Core.IO;

public static class FastqReader
{
    public static List<SequenceRecord> Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream);
        return Read(reader).ToList();
    }

    public static IEnumerable<SequenceRecord> Read(TextReader reader)
    {
        string? line;
        int lineNum = 0;

        while ((line = reader.ReadLine()) != null)
        {
            lineNum++;
            if (line.Length == 0)
                continue;

            if (line[0] != '@')
                throw new FormatException($"Expected '@' at line {lineNum}, got '{line[0]}'");

            string header = line.AsSpan(1).Trim().ToString();

            string? seqLine = reader.ReadLine();
            lineNum++;
            if (seqLine == null)
                throw new FormatException($"Unexpected end of file at line {lineNum}, expected sequence");

            var trimmedSeq = seqLine.AsSpan().Trim();

            string? plusLine = reader.ReadLine();
            lineNum++;
            if (plusLine == null || plusLine.Length == 0 || plusLine[0] != '+')
                throw new FormatException($"Expected '+' line at line {lineNum}");

            string? qualLine = reader.ReadLine();
            lineNum++;
            if (qualLine == null)
                throw new FormatException($"Unexpected end of file at line {lineNum}, expected quality scores");

            var trimmedQual = qualLine.AsSpan().Trim();

            if (trimmedSeq.Length != trimmedQual.Length)
                throw new FormatException(
                    $"Sequence length ({trimmedSeq.Length}) != quality length ({trimmedQual.Length}) at record '{header}'");

            var sequence = new byte[trimmedSeq.Length];
            var qualities = new byte[trimmedSeq.Length];
            bool hasNonNucleotide = false;

            for (int i = 0; i < trimmedSeq.Length; i++)
            {
                char c = trimmedSeq[i];
                byte b = NucleotideHelper.FromChar(c);
                if (b == byte.MaxValue)
                {
                    b = AminoAcidHelper.FromChar(c);
                    if (b != byte.MaxValue)
                        hasNonNucleotide = true;
                    else
                        throw new FormatException($"Invalid character '{c}' in sequence for header '{header}'");
                }
                sequence[i] = b;

                qualities[i] = (byte)(trimmedQual[i] - 33);
            }

            var type = hasNonNucleotide ? SequenceType.Protein
                : SequenceValidator.InferType(sequence);

            yield return new SequenceRecord(header, sequence, qualities, type);
        }
    }
}
