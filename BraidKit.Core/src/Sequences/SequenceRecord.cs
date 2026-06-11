namespace BraidKit.Core.Sequences;

public sealed class SequenceRecord
{
    public string? Header { get; }
    public byte[] Sequence { get; }
    public byte[]? Qualities { get; }
    public SequenceType Type { get; }
    public char Strand { get; }
    public int Frame { get; }

    public int Length => Sequence.Length;

    public SequenceRecord(
        string? header,
        byte[] sequence,
        byte[]? qualities = null,
        SequenceType type = SequenceType.Unknown,
        char strand = '+',
        int frame = 0)
    {
        Header = header;
        Sequence = sequence;
        Qualities = qualities;
        Type = type;
        Strand = strand;
        Frame = frame;
    }

    public double[] ToNumeric(NumericEncoding encoding) =>
        NumericEncoder.Encode(Sequence, Type, encoding);
}

public enum NumericEncoding
{
    GCBias,
    Complement,
    MolecularWeight,
    Hydrophobicity,
    RawNumeric,
}

public enum AmbiguityMode
{
    Strict,
    Skip,
    Expand,
    Placeholder,
    Filter,
}

public enum MaskMode
{
    Upper,
    Keep,
    Remove,
}

public enum GapMode
{
    Keep,
    Remove,
}
