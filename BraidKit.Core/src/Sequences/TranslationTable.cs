namespace BraidKit.Core.Sequences;

public static class TranslationTable
{
    private static readonly byte[] Standard = new byte[4096];

    static TranslationTable()
    {
        Array.Fill(Standard, (byte)AminoAcid.Unknown);

        void Set(string codon, AminoAcid aa)
        {
            byte b0 = NucleotideHelper.FromChar(codon[0]);
            byte b1 = NucleotideHelper.FromChar(codon[1]);
            byte b2 = NucleotideHelper.FromChar(codon[2]);
            int idx = (b0 << 8) | (b1 << 4) | b2;
            Standard[idx] = (byte)aa;
        }

        Set("TTT", AminoAcid.Phe); Set("TTC", AminoAcid.Phe); Set("TTA", AminoAcid.Leu); Set("TTG", AminoAcid.Leu);
        Set("TCT", AminoAcid.Ser); Set("TCC", AminoAcid.Ser); Set("TCA", AminoAcid.Ser); Set("TCG", AminoAcid.Ser);
        Set("TAT", AminoAcid.Tyr); Set("TAC", AminoAcid.Tyr); Set("TAA", AminoAcid.Stop); Set("TAG", AminoAcid.Stop);
        Set("TGT", AminoAcid.Cys); Set("TGC", AminoAcid.Cys); Set("TGA", AminoAcid.Stop); Set("TGG", AminoAcid.Trp);

        Set("CTT", AminoAcid.Leu); Set("CTC", AminoAcid.Leu); Set("CTA", AminoAcid.Leu); Set("CTG", AminoAcid.Leu);
        Set("CCT", AminoAcid.Pro); Set("CCC", AminoAcid.Pro); Set("CCA", AminoAcid.Pro); Set("CCG", AminoAcid.Pro);
        Set("CAT", AminoAcid.His); Set("CAC", AminoAcid.His); Set("CAA", AminoAcid.Gln); Set("CAG", AminoAcid.Gln);
        Set("CGT", AminoAcid.Arg); Set("CGC", AminoAcid.Arg); Set("CGA", AminoAcid.Arg); Set("CGG", AminoAcid.Arg);

        Set("ATT", AminoAcid.Ile); Set("ATC", AminoAcid.Ile); Set("ATA", AminoAcid.Ile); Set("ATG", AminoAcid.Met);
        Set("ACT", AminoAcid.Thr); Set("ACC", AminoAcid.Thr); Set("ACA", AminoAcid.Thr); Set("ACG", AminoAcid.Thr);
        Set("AAT", AminoAcid.Asn); Set("AAC", AminoAcid.Asn); Set("AAA", AminoAcid.Lys); Set("AAG", AminoAcid.Lys);
        Set("AGT", AminoAcid.Ser); Set("AGC", AminoAcid.Ser); Set("AGA", AminoAcid.Arg); Set("AGG", AminoAcid.Arg);

        Set("GTT", AminoAcid.Val); Set("GTC", AminoAcid.Val); Set("GTA", AminoAcid.Val); Set("GTG", AminoAcid.Val);
        Set("GCT", AminoAcid.Ala); Set("GCC", AminoAcid.Ala); Set("GCA", AminoAcid.Ala); Set("GCG", AminoAcid.Ala);
        Set("GAT", AminoAcid.Asp); Set("GAC", AminoAcid.Asp); Set("GAA", AminoAcid.Glu); Set("GAG", AminoAcid.Glu);
        Set("GGT", AminoAcid.Gly); Set("GGC", AminoAcid.Gly); Set("GGA", AminoAcid.Gly); Set("GGG", AminoAcid.Gly);

        Set("AUU", AminoAcid.Ile); Set("AUC", AminoAcid.Ile); Set("AUA", AminoAcid.Ile); Set("AUG", AminoAcid.Met);
        Set("ACU", AminoAcid.Thr); Set("ACC", AminoAcid.Thr); Set("ACA", AminoAcid.Thr); Set("ACG", AminoAcid.Thr);
        Set("AAU", AminoAcid.Asn); Set("AAC", AminoAcid.Asn); Set("AAA", AminoAcid.Lys); Set("AAG", AminoAcid.Lys);
        Set("AGU", AminoAcid.Ser); Set("AGC", AminoAcid.Ser); Set("AGA", AminoAcid.Arg); Set("AGG", AminoAcid.Arg);
        Set("GUU", AminoAcid.Val); Set("GUC", AminoAcid.Val); Set("GUA", AminoAcid.Val); Set("GUG", AminoAcid.Val);
        Set("GCU", AminoAcid.Ala); Set("GCC", AminoAcid.Ala); Set("GCA", AminoAcid.Ala); Set("GCG", AminoAcid.Ala);
        Set("GAU", AminoAcid.Asp); Set("GAC", AminoAcid.Asp); Set("GAA", AminoAcid.Glu); Set("GAG", AminoAcid.Glu);
        Set("GGU", AminoAcid.Gly); Set("GGC", AminoAcid.Gly); Set("GGA", AminoAcid.Gly); Set("GGG", AminoAcid.Gly);
        Set("UAU", AminoAcid.Tyr); Set("UAC", AminoAcid.Tyr); Set("UAA", AminoAcid.Stop); Set("UAG", AminoAcid.Stop);
        Set("UCU", AminoAcid.Ser); Set("UCC", AminoAcid.Ser); Set("UCA", AminoAcid.Ser); Set("UCG", AminoAcid.Ser);
        Set("UGU", AminoAcid.Cys); Set("UGC", AminoAcid.Cys); Set("UGA", AminoAcid.Stop); Set("UGG", AminoAcid.Trp);
        Set("UUU", AminoAcid.Phe); Set("UUC", AminoAcid.Phe); Set("UUA", AminoAcid.Leu); Set("UUG", AminoAcid.Leu);
        Set("CUU", AminoAcid.Leu); Set("CUC", AminoAcid.Leu); Set("CUA", AminoAcid.Leu); Set("CUG", AminoAcid.Leu);
        Set("CCU", AminoAcid.Pro); Set("CCC", AminoAcid.Pro); Set("CCA", AminoAcid.Pro); Set("CCG", AminoAcid.Pro);
        Set("CAU", AminoAcid.His); Set("CAC", AminoAcid.His); Set("CAA", AminoAcid.Gln); Set("CAG", AminoAcid.Gln);
        Set("CGU", AminoAcid.Arg); Set("CGC", AminoAcid.Arg); Set("CGA", AminoAcid.Arg); Set("CGG", AminoAcid.Arg);
    }

    /// <summary>The Standard code's lookup table, exposed so <see cref="GeneticCode"/> can clone/override it.</summary>
    internal static byte[] StandardTable => Standard;

    public static byte TranslateCodon(ReadOnlySpan<byte> codon) => TranslateCodon(codon, null);

    /// <param name="code">Genetic code to translate under; <c>null</c> (default) = Standard.</param>
    public static byte TranslateCodon(ReadOnlySpan<byte> codon, GeneticCode? code)
    {
        if (codon.Length < 3) return (byte)AminoAcid.Unknown;
        var table = code is not null ? code.Table : Standard;
        return table[(codon[0] << 8) | (codon[1] << 4) | codon[2]];
    }

    public static byte[] Translate(ReadOnlySpan<byte> dnaSequence) => Translate(dnaSequence, null);

    /// <param name="code">Genetic code to translate under; <c>null</c> (default) = Standard.</param>
    public static byte[] Translate(ReadOnlySpan<byte> dnaSequence, GeneticCode? code)
    {
        int proteinLength = dnaSequence.Length / 3;
        var result = new byte[proteinLength];
        var table = code is not null ? code.Table : Standard;
        for (int i = 0; i < proteinLength; i++)
        {
            int idx = i * 3;
            result[i] = table[(dnaSequence[idx] << 8) | (dnaSequence[idx + 1] << 4) | dnaSequence[idx + 2]];
        }
        return result;
    }
}
