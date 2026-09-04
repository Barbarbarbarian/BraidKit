using Sequentia.Core;

namespace BraidKit.Core.Sequences;

/// <summary>
/// Substitution matrices for Smith-Waterman alignment. BLOSUM62 is indexed by
/// <see cref="AminoAcid"/> codes 0-19, whose alphabetical order
/// (A R N D C Q E G H I L K M F P S T W Y V) matches the canonical BLOSUM62
/// row/column layout exactly. Stop/Gap/Unknown and any other byte score like X (-1).
/// </summary>
public static class ScoringMatrices
{
    /// <summary>
    /// Canonical BLOSUM62 (Henikoff &amp; Henikoff 1992), flat 20x20 in
    /// A R N D C Q E G H I L K M F P S T W Y V order.
    /// </summary>
    private static readonly int[] Blosum62Table =
    [
         4, -1, -2, -2,  0, -1, -1,  0, -2, -1, -1, -1, -1, -2, -1,  1,  0, -3, -2,  0,
        -1,  5,  0, -2, -3,  0,  2, -3,  0, -3, -2,  2, -2, -3, -2, -1, -1, -3, -2, -3,
        -2,  0,  6,  1, -3,  0,  0,  0,  1, -3, -3,  0, -2, -3, -2,  1,  0, -4, -2, -3,
        -2, -2,  1,  6, -3,  0,  2, -1, -1, -3, -4, -1, -3, -3, -1,  0, -1, -4, -3, -3,
         0, -3, -3, -3,  9, -3, -4, -3, -3, -1, -1, -3, -1, -2, -3, -1, -1, -2, -2, -1,
        -1,  0,  0,  0, -3,  5,  2, -2,  0, -3, -2,  1,  0, -3, -1,  0, -1, -2, -1, -2,
        -1,  2,  0,  2, -4,  2,  5, -2,  0, -3, -3,  1, -2, -3, -1,  0, -1, -3, -2, -2,
         0, -3,  0, -1, -3, -2, -2,  6, -2, -4, -4, -2, -3, -3, -2,  0, -2, -2, -3, -3,
        -2,  0,  1, -1, -3,  0,  0, -2,  8, -3, -3, -1, -2, -1, -2, -1, -2, -2,  2, -3,
        -1, -3, -3, -3, -1, -3, -3, -4, -3,  4,  2, -3,  1,  0, -3, -2, -1, -3, -1,  3,
        -1, -2, -3, -4, -1, -2, -3, -4, -3,  2,  4, -2,  2,  0, -3, -2, -1, -2, -1,  1,
        -1,  2,  0, -1, -3,  1,  1, -2, -1, -3, -2,  5, -1, -3, -1,  0, -1, -3, -2, -2,
        -1, -2, -2, -3, -1,  0, -2, -3, -2,  1,  2, -1,  5,  0, -2, -1, -1, -1, -1,  1,
        -2, -3, -3, -3, -2, -3, -3, -3, -1,  0,  0, -3,  0,  6, -4, -2, -2,  1,  3, -1,
        -1, -2, -2, -1, -3, -1, -1, -2, -2, -3, -3, -1, -2, -4,  7, -1, -1, -4, -3, -2,
         1, -1,  1,  0, -1,  0,  0,  0, -1, -2, -2,  0, -1, -2, -1,  4,  1, -3, -2, -2,
         0, -1,  0, -1, -1, -1, -1, -2, -2, -1, -1, -1, -1, -2, -1,  1,  5, -2, -2,  0,
        -3, -3, -4, -4, -2, -2, -3, -2, -2, -3, -2, -3, -1,  1, -4, -3, -2, 11,  2, -3,
        -2, -2, -2, -3, -2, -1, -2, -3,  2, -1, -1, -2, -1,  3, -3, -2, -2,  2,  7, -1,
         0, -3, -3, -3, -1, -2, -2, -3, -3,  3,  1, -2,  1, -1, -2, -2,  0, -3, -1,  4,
    ];

    /// <summary>BLOSUM62 protein matrix — the NCBI BLAST default, tuned for comparisons
    /// around ~62% pairwise identity; usable from ~90% down to ~30%.</summary>
    public static DenseByteMatrix Blosum62() => DenseByteMatrix.Symmetric(
        20,
        (x, y) => x < 20 && y < 20 ? Blosum62Table[x * 20 + y] : -1,
        fallback: -1);

    /// <summary>Simple nucleotide matrix: match +5, mismatch -4 (blastn tradition).
    /// IUPAC ambiguity codes score as mismatches — use only for plain A/T/C/G work.</summary>
    public static DenseByteMatrix DnaSimple() => DenseByteMatrix.Symmetric(
        256,
        (x, y) => x == y ? 5 : -4,
        fallback: -4);
}
