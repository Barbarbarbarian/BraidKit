namespace BraidKit.Core.DataSource;

public sealed class SeqSearchResult
{
    public int TotalCount { get; init; }
    public IReadOnlyList<SeqRecord> Records { get; init; } = [];
    public required string Query { get; init; }
    public required string Database { get; init; }

    /// <summary>
    /// Soft validation warnings detected by the service (non-fatal). Example: the user requested
    /// <c>Homo sapiens</c> but some returned records belong to other species — NCBI's organism
    /// filter is loose and sometimes lets non-matching organisms through, so the service flags it
    /// rather than silently returning mixed-species results. Front-ends surface these alongside
    /// the result rows (CLI: stderr; MCP: prepended ⚠ lines).
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
