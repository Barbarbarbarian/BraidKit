namespace BraidKit.Core.DataSource;

public sealed class SeqRecord
{
    public required string Accession { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    public string? Organism { get; init; }
    public int Length { get; init; }
    public string? SequenceType { get; init; }
    public string? Url { get; init; }
    public required string Database { get; init; }
    public string? Sequence { get; init; }

    /// <summary>
    /// Soft validation warnings about this specific record (non-fatal). Example: the accession
    /// prefix (e.g. <c>NR_</c> for non-coding RNA) does not match the record's description —
    /// suggesting a wrong accession version or an identity mix-up (the "NR_003285 wrong-version"
    /// trap). Front-ends surface these alongside the record (CLI: stderr; MCP: ⚠ line).
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public override string ToString()
    {
        var lines = new List<string>
        {
            $"Accession: {Accession}",
            $"Database:  {Database}",
        };
        if (Name is not null) lines.Add($"Name:      {Name}");
        if (Description is not null) lines.Add($"Desc:      {Description}");
        if (Organism is not null) lines.Add($"Organism:  {Organism}");
        if (SequenceType is not null) lines.Add($"Type:      {SequenceType}");
        lines.Add($"Length:    {Length:N0}");
        if (Url is not null) lines.Add($"URL:       {Url}");
        return string.Join("\n", lines);
    }
}
