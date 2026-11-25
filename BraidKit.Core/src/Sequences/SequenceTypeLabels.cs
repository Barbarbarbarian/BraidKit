namespace BraidKit.Core.Sequences;

/// <summary>Shared unit labels for "Length: N <label>" output lines.</summary>
public static class SequenceTypeLabels
{
    public static string GetTypeLabel(SequenceType type) => type switch
    {
        SequenceType.DNA => "bp",
        SequenceType.RNA => "bp",
        SequenceType.Protein => "aa",
        _ => "symbols (type inferred as Unknown — no T/U and no protein-only letters; nucleotide-coded)",
    };
}
