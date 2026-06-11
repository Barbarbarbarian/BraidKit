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
                    result[i] = sequence[i] is 2 or 3 ? 1.0 : 0.0;
                break;

            case NumericEncoding.Complement:
                for (int i = 0; i < sequence.Length; i++)
                    result[i] = sequence[i] switch
                    {
                        0 => 1.0,   // A → T
                        1 => -1.0,  // T → A
                        2 => -1.0,  // C → G
                        3 => 1.0,   // G → C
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
