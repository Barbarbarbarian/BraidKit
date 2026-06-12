namespace BraidKit.Core.DataSource;

public sealed class SeqSearchRequest
{
    public required string Query { get; init; }
    public required string Database { get; init; }
    public int MaxResults { get; init; } = 20;
    public string? Organism { get; init; }
}
