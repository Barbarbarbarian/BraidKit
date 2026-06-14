namespace BraidKit.Core.DataSource;

/// <summary>
/// ClinVar clinical variant interpretation lookup (NCBI E-utilities, db=clinvar). Distinct from
/// <see cref="ISequenceService"/> (which is search/fetch of sequence records) — ClinVar returns
/// clinical significance, review status, conditions and genomic coordinates for variants, the
/// natural complement to <c>MutationAnalyzer</c>/<c>validate-mutation</c>.
/// </summary>
public interface IClinVarService
{
    /// <summary>Search ClinVar by a free-text term (e.g. "TP53 R175H", "BRCA1 c.5266dupC").</summary>
    Task<ClinVarSearchResult> SearchAsync(ClinVarRequest request, CancellationToken ct = default);

    /// <summary>Fetch a single variation record by its ClinVar UID.</summary>
    Task<ClinVarRecord?> FetchAsync(string variationId, CancellationToken ct = default);
}
