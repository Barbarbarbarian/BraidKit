namespace BraidKit.Core.IO;

using BraidKit.Core.Sequences;

public static class SequenceValidator
{
    public static SequenceType InferType(ReadOnlySpan<char> sequence)
    {
        bool hasU = false;
        bool hasT = false;
        bool hasNonDnaRna = false;

        foreach (char c in sequence)
        {
            char upper = char.ToUpperInvariant(c);
            if (upper == 'U') hasU = true;
            else if (upper == 'T') hasT = true;
            else if (upper is not ('A' or 'C' or 'G' or 'N' or '-'
                or 'R' or 'Y' or 'S' or 'W' or 'K' or 'M'
                or 'B' or 'D' or 'H' or 'V' or '.'))
            {
                if (upper is >= 'A' and <= 'Z')
                    hasNonDnaRna = true;
            }
        }

        if (hasNonDnaRna) return SequenceType.Protein;
        if (hasU && !hasT) return SequenceType.RNA;
        if (hasT) return SequenceType.DNA;
        return SequenceType.Unknown;
    }

    public static SequenceType InferType(ReadOnlySpan<byte> sequence)
    {
        for (int i = 0; i < sequence.Length; i++)
        {
            byte b = sequence[i];
            if (b > (byte)Nucleotide.Gap)
                return SequenceType.Protein;
        }
        return SequenceType.DNA;
    }

    public static bool IsValidForType(ReadOnlySpan<byte> sequence, SequenceType type)
    {
        return type switch
        {
            SequenceType.DNA or SequenceType.RNA => IsValidNucleotide(sequence),
            SequenceType.Protein => IsValidAminoAcid(sequence),
            _ => true,
        };
    }

    public static bool IsValidNucleotide(ReadOnlySpan<byte> sequence)
    {
        for (int i = 0; i < sequence.Length; i++)
        {
            if (sequence[i] > (byte)Nucleotide.Gap)
                return false;
        }
        return true;
    }

    public static bool IsValidAminoAcid(ReadOnlySpan<byte> sequence)
    {
        for (int i = 0; i < sequence.Length; i++)
        {
            if (sequence[i] > (byte)AminoAcid.Unknown)
                return false;
        }
        return true;
    }

    public static (bool valid, int errorPos) FindFirstInvalid(ReadOnlySpan<byte> sequence, SequenceType type)
    {
        byte maxValid = type is SequenceType.DNA or SequenceType.RNA
            ? (byte)Nucleotide.Gap
            : (byte)AminoAcid.Unknown;

        for (int i = 0; i < sequence.Length; i++)
        {
            if (sequence[i] > maxValid)
                return (false, i);
        }
        return (true, -1);
    }
}
