namespace BraidKit.Core.DataSource;

/// <summary>
/// Parameters for a ClinVar search. Mirrors the shape of <see cref="SeqSearchRequest"/> but adds
/// <see cref="Offset"/> for pagination (ClinVar supports retstart) and <see cref="Sort"/> (ClinVar
/// honours sort=relevance by default).
/// </summary>
public sealed class ClinVarRequest
{
    /// <summary>Free-text ClinVar query, e.g. "TP53 R175H" or "BRCA1[Gene] AND pathogenic".</summary>
    public required string Query { get; init; }

    /// <summary>Max records returned (retmax). Default 20.</summary>
    public int MaxResults { get; init; } = 20;

    /// <summary>Result offset for pagination (retstart). Default 0.</summary>
    public int Offset { get; init; } = 0;

    /// <summary>Optional sort key passed through to NCBI (e.g. "relevance", "last_evaluated").</summary>
    public string? Sort { get; init; }
}
