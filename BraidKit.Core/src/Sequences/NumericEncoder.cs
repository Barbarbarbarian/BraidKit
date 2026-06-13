namespace BraidKit.Core.Sequences;

public static class NumericEncoder
{
    public static double[] Encode(ReadOnlySpan<byte> sequence, SequenceType type, NumericEncoding encoding)
    {
        var result = new double[sequence.Length];
        switch (encoding)
        {
            case NumericEncoding.GCBias:
                for (int i = 0; i < sequence.Length; i++)
                    result[i] = NucleotideHelper.IsGc(sequence[i]) ? 1.0 : 0.0;
                break;

            case NumericEncoding.Complement:
                // Complement-pair encoding (see Docs/plan.md: A<->T = +1, C<->G = -1):
                // complementary bases share a value. The previous values (A,G=+1 / T,C=-1)
                // were purine/pyrimidine, a different signal that contradicted the spec.
                for (int i = 0; i < sequence.Length; i++)
                    result[i] = sequence[i] switch
                    {
                        0 => 1.0,   // A
                        1 => 1.0,   // T   (A <-> T complement pair)
                        2 => -1.0,  // C
                        3 => -1.0,  // G   (C <-> G complement pair)
                        _ => 0.0,
                    };
                break;

            case NumericEncoding.RawNumeric:
                for (int i = 0; i < sequence.Length; i++)
                    result[i] = sequence[i];
                break;

            case NumericEncoding.MolecularWeight when type == SequenceType.Protein:
                for (int i = 0; i < sequence.Length; i++)
                    result[i] = AminoAcidHelper.GetMolecularWeight(sequence[i]);
                break;

            case NumericEncoding.Hydrophobicity when type == SequenceType.Protein:
                for (int i = 0; i < sequence.Length; i++)
                    result[i] = AminoAcidHelper.GetHydrophobicity(sequence[i]);
                break;

            default:
                for (int i = 0; i < sequence.Length; i++)
                    result[i] = sequence[i];
                break;
        }
        return result;
    }
}
