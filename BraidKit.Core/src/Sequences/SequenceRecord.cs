namespace BraidKit.Core.Sequences;

public sealed class SequenceRecord
{
    public string? Header { get; }
    public byte[] Sequence { get; }
    public byte[]? Qualities { get; }
    public SequenceType Type { get; }
    public char Strand { get; }
    public int Frame { get; }

    /// <summary>Genetic code to translate under (GenBank /transl_table= or a --table override). Null = Standard.</summary>
    public GeneticCode? GeneticCode { get; }

    public int Length => Sequence.Length;

    public SequenceRecord(
        string? header,
        byte[] sequence,
        byte[]? qualities = null,
        SequenceType type = SequenceType.Unknown,
        char strand = '+',
        int frame = 0,
        GeneticCode? geneticCode = null)
    {
        Header = header;
        Sequence = sequence;
        Qualities = qualities;
        Type = type;
        Strand = strand;
        Frame = frame;
        GeneticCode = geneticCode;
    }

    public double[] ToNumeric(NumericEncoding encoding) =>
        NumericEncoder.Encode(Sequence, Type, encoding);

    public SequenceRecord Subsequence(int start, int end)
    {
        var s = Math.Max(0, start - 1);
        var e = Math.Min(Length, end);
        if (s >= e) throw new ArgumentException($"Invalid region: start={start}, end={end}");

        var seq = Sequence.AsSpan(s, e - s).ToArray();
        var qual = Qualities?.AsSpan(s, e - s).ToArray();
        return new SequenceRecord(
            $"{Header} [region {start}-{end}]",
            seq,
            qual,
            Type,
            Strand,
            Frame,
            GeneticCode);
    }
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
