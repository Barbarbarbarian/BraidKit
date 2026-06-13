namespace BraidKit.Core.Sequences;

/// <summary>
/// A genetic code — the codon→amino-acid "codepage". The Standard code (NCBI table 1) is the
/// near-universal one used by nuclear genomes. Alternative codes (mitochondrial, chloroplast,
/// etc.) differ from Standard in only a handful of codons, so they are encoded here as overrides
/// on Standard rather than as full 4096-entry tables.
/// </summary>
public sealed class GeneticCode
{
    internal byte[] Table { get; }

    private GeneticCode(byte[] table) => Table = table;

    /// <summary>NCBI translation table 1 — the near-universal code (nuclear genomes).</summary>
    public static GeneticCode Standard { get; } = new(TranslationTable.StandardTable);

    /// <summary>NCBI translation table 2 — vertebrate mitochondrial DNA.</summary>
    /// <remarks>Diffs from Standard: TGA→Trp, AGA→Stop, AGG→Stop, ATA→Met.</remarks>
    public static GeneticCode VertebrateMitochondrial { get; } = StandardWith(
        ("TGA", AminoAcid.Trp),   // Stop -> Trp
        ("AGA", AminoAcid.Stop),  // Arg  -> Stop
        ("AGG", AminoAcid.Stop),  // Arg  -> Stop
        ("ATA", AminoAcid.Met));  // Ile  -> Met

    /// <summary>Resolve an NCBI translation-table number to a GeneticCode. Unknown → Standard.</summary>
    public static GeneticCode FromNcbiTable(int ncbiTable) => ncbiTable switch
    {
        1 => Standard,
        2 => VertebrateMitochondrial,
        _ => Standard,
    };

    private static GeneticCode StandardWith(params (string Codon, AminoAcid Aa)[] overrides)
    {
        var t = (byte[])TranslationTable.StandardTable.Clone();
        foreach (var (codon, aa) in overrides)
            t[CodonIndex(codon)] = (byte)aa;
        return new GeneticCode(t);
    }

    private static int CodonIndex(string codon) =>
        (NucleotideHelper.FromChar(codon[0]) << 8)
        | (NucleotideHelper.FromChar(codon[1]) << 4)
        | NucleotideHelper.FromChar(codon[2]);
}
