namespace BraidKit.Core.DataSource;

/// <summary>Result of a ClinVar search. Mirrors <see cref="SeqSearchResult"/>.</summary>
public sealed class ClinVarSearchResult
{
    public int TotalCount { get; init; }
    public IReadOnlyList<ClinVarRecord> Records { get; init; } = [];
    public required string Query { get; init; }
    public string Database => "clinvar";
}
