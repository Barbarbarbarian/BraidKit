namespace BraidKit.Core.DataSource;

/// <summary>
/// Single source of truth for which sequence databases exist and how to construct their
/// services. Both the CLI and MCP host build their service registries from here so the two
/// surfaces cannot drift (e.g. a database registered for one but not the other).
/// </summary>
public static class ServiceFactory
{
    public static readonly string[] KnownDatabases = ["ncbi", "ensembl", "uniprot", "cbioportal"];

    /// <summary>The caller owns the <paramref name="http"/> lifecycle (CLI: per-call; MCP: shared singleton).</summary>
    public static ISequenceService? Create(string db, HttpClient http) => db.ToLowerInvariant() switch
    {
        "ncbi" => new NcbiService(http),
        "ensembl" => new EnsemblService(http),
        "uniprot" => new UniProtService(http),
        "cbioportal" => new CBioPortalService(http),
        _ => null,
    };

    /// <summary>
    /// Construct the BLAST client (NCBI Common URL API). BLAST is intentionally NOT in
    /// <see cref="Create(string,HttpClient)"/> / <see cref="KnownDatabases"/>: those gate the
    /// <c>ISequenceService</c> search/fetch surface, and BLAST's submit→poll→fetch model does not fit
    /// that contract. Exposing it here keeps CLI and MCP from drifting on construction.
    /// Caller owns <paramref name="http"/> (CLI: per-call; MCP: shared singleton).
    /// </summary>
    public static IBlastService CreateBlastService(HttpClient http) => new BlastService(http);

    /// <summary>
    /// Construct the ClinVar client. Like BLAST, ClinVar does not fit <c>ISequenceService</c>: it
    /// returns variant interpretations (clinical significance / conditions / coordinates), not
    /// fetchable sequences, and is the natural complement to <c>validate-mutation</c>. Exposed here
    /// so CLI and MCP cannot drift on construction.
    /// </summary>
    public static IClinVarService CreateClinVarService(HttpClient http) => new ClinVarService(http);
}
