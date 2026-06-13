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
}
