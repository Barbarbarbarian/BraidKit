using System.Runtime.CompilerServices;

namespace BraidKit.Core.Sequences;

public static class AminoAcidHelper
{
    private static readonly char[] ToChar =
    [
        'A', 'R', 'N', 'D', 'C', 'Q', 'E', 'G', 'H', 'I',
        'L', 'K', 'M', 'F', 'P', 'S', 'T', 'W', 'Y', 'V',
        '*', '-', 'X',
    ];

    private static readonly byte[] FromUpper = BuildFromUpper();

    private static byte[] BuildFromUpper()
    {
        var table = new byte[256];
        Array.Fill(table, byte.MaxValue);

        void Set(char c, byte val)
        {
            table[c] = val;
            table[c | 0x20] = val;
        }

        Set('A', (byte)AminoAcid.Ala);
        Set('C', (byte)AminoAcid.Cys);
        Set('D', (byte)AminoAcid.Asp);
        Set('E', (byte)AminoAcid.Glu);
        Set('F', (byte)AminoAcid.Phe);
        Set('G', (byte)AminoAcid.Gly);
        Set('H', (byte)AminoAcid.His);
        Set('I', (byte)AminoAcid.Ile);
        Set('K', (byte)AminoAcid.Lys);
        Set('L', (byte)AminoAcid.Leu);
        Set('M', (byte)AminoAcid.Met);
        Set('N', (byte)AminoAcid.Asn);
        Set('P', (byte)AminoAcid.Pro);
        Set('Q', (byte)AminoAcid.Gln);
        Set('R', (byte)AminoAcid.Arg);
        Set('S', (byte)AminoAcid.Ser);
        Set('T', (byte)AminoAcid.Thr);
        Set('V', (byte)AminoAcid.Val);
        Set('W', (byte)AminoAcid.Trp);
        Set('Y', (byte)AminoAcid.Tyr);
        Set('*', (byte)AminoAcid.Stop);
        Set('-', (byte)AminoAcid.Gap);
        Set('X', (byte)AminoAcid.Unknown);

        return table;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static char GetChar(byte aminoAcid) => (char)ToChar[aminoAcid];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte FromChar(char c) =>
        (uint)c < 256 ? FromUpper[c] : byte.MaxValue;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsValid(byte aminoAcid) => aminoAcid <= (byte)AminoAcid.Unknown;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsStop(byte aminoAcid) => aminoAcid == (byte)AminoAcid.Stop;

    public static string ToString(ReadOnlySpan<byte> sequence)
    {
        var chars = new char[sequence.Length];
        for (int i = 0; i < sequence.Length; i++)
        {
            chars[i] = (char)ToChar[sequence[i]];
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
                throw new ArgumentException($"Invalid amino acid character: '{sequence[i]}' at position {i}");
            }
            result[i] = b;
        }
        return result;
    }

    public static double GetMolecularWeight(byte aminoAcid) => aminoAcid switch
    {
        0  =>  89.09,
        1  => 174.20,
        2  => 132.12,
        3  => 133.10,
        4  => 121.16,
        5  => 146.15,
        6  => 147.13,
        7  =>  75.07,
        8  => 155.16,
        9  => 131.18,
        10 => 131.18,
        11 => 146.19,
        12 => 149.21,
        13 => 165.19,
        14 => 115.13,
        15 => 105.09,
        16 => 119.12,
        17 => 204.23,
        18 => 181.19,
        19 => 117.15,
        _  => 0,
    };

    public static double GetHydrophobicity(byte aminoAcid) => aminoAcid switch
    {
        0  =>  1.8,
        1  => -4.5,
        2  => -3.5,
        3  => -3.5,
        4  =>  2.5,
        5  => -3.5,
        6  => -3.5,
        7  => -0.4,
        8  => -3.2,
        9  =>  4.5,
        10 =>  3.8,
        11 => -3.9,
        12 =>  1.9,
        13 =>  2.8,
        14 => -1.6,
        15 => -0.8,
        16 => -0.7,
        17 => -0.9,
        18 => -1.3,
        19 =>  4.2,
        _  =>  0,
    };
}
