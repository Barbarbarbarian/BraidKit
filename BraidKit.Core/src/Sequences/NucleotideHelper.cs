using System.Runtime.CompilerServices;

namespace BraidKit.Core.Sequences;

public static class NucleotideHelper
{
    private static readonly char[] ToChar =
    [
        'A', 'T', 'C', 'G', 'N', 'R', 'Y', 'S', 'W', 'K', 'M', 'B', 'D', 'H', 'V', '-',
    ];

    private static readonly byte[] FromUpper = BuildFromUpper();

    private static readonly byte[] Complement =
    [
        (byte)Nucleotide.T, (byte)Nucleotide.A, (byte)Nucleotide.G, (byte)Nucleotide.C,
        (byte)Nucleotide.N, (byte)Nucleotide.Y, (byte)Nucleotide.R, (byte)Nucleotide.S,
        (byte)Nucleotide.W, (byte)Nucleotide.M, (byte)Nucleotide.K, (byte)Nucleotide.V,
        (byte)Nucleotide.H, (byte)Nucleotide.D, (byte)Nucleotide.B, (byte)Nucleotide.Gap,
    ];

    private static readonly char[] ToRnaChar =
    [
        'A', 'U', 'C', 'G', 'N', 'R', 'Y', 'S', 'W', 'K', 'M', 'B', 'D', 'H', 'V', '-',
    ];

    private static byte[] BuildFromUpper()
    {
        var table = new byte[256];
        Array.Fill(table, byte.MaxValue);
        Set(table, 'A', (byte)Nucleotide.A);
        Set(table, 'B', (byte)Nucleotide.B);
        Set(table, 'C', (byte)Nucleotide.C);
        Set(table, 'D', (byte)Nucleotide.D);
        Set(table, 'G', (byte)Nucleotide.G);
        Set(table, 'H', (byte)Nucleotide.H);
        Set(table, 'K', (byte)Nucleotide.K);
        Set(table, 'M', (byte)Nucleotide.M);
        Set(table, 'N', (byte)Nucleotide.N);
        Set(table, 'R', (byte)Nucleotide.R);
        Set(table, 'S', (byte)Nucleotide.S);
        Set(table, 'T', (byte)Nucleotide.T);
        Set(table, 'U', (byte)Nucleotide.T);
        Set(table, 'V', (byte)Nucleotide.V);
        Set(table, 'W', (byte)Nucleotide.W);
        Set(table, 'Y', (byte)Nucleotide.Y);
        Set(table, '-', (byte)Nucleotide.Gap);
        return table;
    }

    private static void Set(byte[] table, char c, byte val)
    {
        table[c] = val;
        table[c | 0x20] = val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static char GetChar(byte nucleotide) => (char)ToChar[nucleotide];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static char GetRnaChar(byte nucleotide) => (char)ToRnaChar[nucleotide];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte FromChar(char c) =>
        (uint)c < 256 ? FromUpper[c] : byte.MaxValue;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte GetComplement(byte nucleotide) => Complement[nucleotide];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsValid(byte nucleotide) => nucleotide < 16;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsUnambiguous(byte nucleotide) => nucleotide < 4;

    /// <summary>G (2) or C (3) — a strong/GC base.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsGc(byte nucleotide) => nucleotide is (byte)Nucleotide.G or (byte)Nucleotide.C;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsAmbiguous(byte nucleotide) => nucleotide is >= 4 and < 15;

    /// <summary>Count ambiguous codes (N, IUPAC, gaps — codes 4-14). Unambiguous A/T/C/G excluded.</summary>
    public static int CountAmbiguous(ReadOnlySpan<byte> sequence)
    {
        int count = 0;
        foreach (var b in sequence)
        {
            if (IsAmbiguous(b)) count++;
        }
        return count;
    }

    /// <summary>
    /// Count G/C and A/T (unambiguous) bases. Ambiguous codes (N, gaps, IUPAC) are excluded
    /// from both the counts and the denominator, so GC% = Gc / Unambiguous.
    /// </summary>
    public static (int Gc, int At, int Unambiguous) ComputeGc(ReadOnlySpan<byte> sequence)
    {
        int gc = 0, at = 0;
        foreach (var b in sequence)
        {
            if (b == (byte)Nucleotide.G || b == (byte)Nucleotide.C) gc++;
            else if (b == (byte)Nucleotide.A || b == (byte)Nucleotide.T) at++;
        }
        return (gc, at, gc + at);
    }

    public static void ReverseComplement(Span<byte> sequence)
    {
        int i = 0;
        int j = sequence.Length - 1;
        while (i < j)
        {
            byte tmp = Complement[sequence[i]];
            sequence[i] = Complement[sequence[j]];
            sequence[j] = tmp;
            i++;
            j--;
        }
        if (i == j)
        {
            sequence[i] = Complement[sequence[i]];
        }
    }

    public static byte[] GetReverseComplement(ReadOnlySpan<byte> sequence)
    {
        var result = new byte[sequence.Length];
        for (int i = 0; i < sequence.Length; i++)
        {
            result[i] = Complement[sequence[^(i + 1)]];
        }
        return result;
    }

    public static string ToString(ReadOnlySpan<byte> sequence, SequenceType type = SequenceType.DNA)
    {
        var chars = new char[sequence.Length];
        bool isRna = type == SequenceType.RNA;
        for (int i = 0; i < sequence.Length; i++)
        {
            chars[i] = isRna ? (char)ToRnaChar[sequence[i]] : (char)ToChar[sequence[i]];
        }
        return new string(chars);
    }

    public static byte[] Parse(string sequence)
    {
        var result = new byte[sequence.Length];
        for (int i = 0; i < sequence.Length; i++)
        {
            byte b = FromChar(sequence[i]);
            if (b == byte.MaxValue)
            {
                throw new ArgumentException($"Invalid nucleotide character: '{sequence[i]}' at position {i}");
            }
            result[i] = b;
        }
        return result;
    }
}
