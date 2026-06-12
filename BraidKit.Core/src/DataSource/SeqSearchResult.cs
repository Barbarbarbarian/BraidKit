namespace BraidKit.Core.DataSource;

public sealed class SeqSearchResult
{
    public int TotalCount { get; init; }
    public IReadOnlyList<SeqRecord> Records { get; init; } = [];
    public required string Query { get; init; }
    public required string Database { get; init; }
}
