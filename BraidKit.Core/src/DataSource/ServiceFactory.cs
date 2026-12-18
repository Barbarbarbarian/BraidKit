namespace BraidKit.Core.DataSource;

/// <summary>
/// Single source of truth for which sequence databases exist and how to construct their
/// services. Both the CLI and MCP host build their service registries from here so the two
/// surfaces cannot drift (e.g. a database registered for one but not the other).
/// </summary>
public static class ServiceFactory
{
    public static readonly string[] KnownDatabases = ["ncbi", "ensembl", "uniprot", "cbioportal"];

    /// <summary>
    /// Construct an <see cref="ISequenceService"/> from a shared <see cref="HttpClient"/>. The
    /// caller owns the client's lifecycle (CLI: per-call; MCP: shared singleton).
    ///
    /// NCBI services (<c>ncbi</c>) are automatically wrapped with <see cref="NcbiHttpHandler"/>
    /// (retry on 429/5xx + <c>NCBI_API_KEY</c> injection). Other databases use the caller's
    /// client as-is. This overload cannot stack handlers onto an existing <see cref="HttpClient"/>
    /// (handlers are fixed at client construction), so the NCBI branch constructs its own client
    /// around a default <see cref="HttpClientHandler"/>. Prefer the
    /// <see cref="Create(string, HttpMessageHandler)"/> overload when you already manage a handler
    /// (e.g. MCP's singleton pool) — it stacks <see cref="NcbiHttpHandler"/> onto YOUR handler so
    /// the NCBI service reuses your connection pool / SocketsHttpHandler config.
    /// </summary>
    public static ISequenceService? Create(string db, HttpClient http, TimeSpan? timeout = null) => db.ToLowerInvariant() switch
    {
        // NCBI gets its own client with the retry/api-key handler; the caller's `http` is ignored
        // for NCBI only (handlers cannot be retrofitted onto an existing HttpClient). Non-NCBI
        // services continue to share the caller's client. `timeout` applies to the freshly
        // constructed NCBI client — the caller's client keeps its own Timeout elsewhere.
        "ncbi" => new NcbiService(MakeClient(new NcbiHttpHandler(), timeout)),
        "ensembl" => new EnsemblService(http),
        "uniprot" => new UniProtService(http),
        "cbioportal" => new CBioPortalService(http),
        _ => null,
    };

    /// <summary>
    /// Construct an <see cref="ISequenceService"/> from a shared <paramref name="handler"/>. The
    /// caller owns the handler's lifecycle. NCBI services stack <see cref="NcbiHttpHandler"/> on
    /// top of <paramref name="handler"/>; other databases wrap it directly. Use this overload
    /// when you already manage a handler (MCP's singleton pool, test stubs) so the NCBI service
    /// reuses your connection pool rather than spinning up its own. <paramref name="timeout"/>
    /// is applied to the constructed client — without it every fresh <see cref="HttpClient"/>
    /// silently reverts to the default 100 s, which is exactly how a caller-supplied
    /// <c>--timeout</c> can end up ignored.
    /// </summary>
    public static ISequenceService? Create(string db, HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        var dbNorm = db.ToLowerInvariant();
        var http = dbNorm == "ncbi"
            ? MakeClient(new NcbiHttpHandler(Environment.GetEnvironmentVariable("NCBI_API_KEY") ?? "", handler), timeout)
            : MakeClient(handler, timeout);
        return dbNorm switch
        {
            "ncbi" => new NcbiService(http),
            "ensembl" => new EnsemblService(http),
            "uniprot" => new UniProtService(http),
            "cbioportal" => new CBioPortalService(http),
            _ => null,
        };
    }

    private static HttpClient MakeClient(HttpMessageHandler handler, TimeSpan? timeout)
    {
        var client = new HttpClient(handler);
        if (timeout is not null) client.Timeout = timeout.Value;
        return client;
    }

    /// <summary>
    /// Typed <see cref="NcbiService"/> constructor for NCBI-specific surfaces that don't fit
    /// <see cref="ISequenceService"/> — e.g. GenBank flatfile fetch (<c>fetch-seq --format
    /// genbank</c>, BK-8), which returns annotated text rather than a <see cref="SeqRecord"/>.
    /// Stacks <see cref="NcbiHttpHandler"/> exactly like the <c>ncbi</c> arm of
    /// <see cref="Create(string,HttpMessageHandler,TimeSpan?)"/>.
    /// </summary>
    public static NcbiService CreateNcbiService(HttpMessageHandler handler, TimeSpan? timeout = null) =>
        new(MakeClient(new NcbiHttpHandler(Environment.GetEnvironmentVariable("NCBI_API_KEY") ?? "", handler), timeout));

    /// <summary>
    /// Construct the BLAST client (NCBI Common URL API). BLAST is intentionally NOT in
    /// <see cref="Create(string,HttpClient)"/> / <see cref="KnownDatabases"/>: those gate the
    /// <c>ISequenceService</c> search/fetch surface, and BLAST's submit→poll→fetch model does not fit
    /// that contract. Exposing it here keeps CLI and MCP from drifting on construction.
    /// Caller owns <paramref name="http"/> (CLI: per-call; MCP: shared singleton).
    /// </summary>
    public static IBlastService CreateBlastService(HttpClient http) => new BlastService(http);

    /// <summary>
    /// Construct the BLAST client from a handler with an explicit timeout. The handler is wrapped
    /// with <see cref="NcbiHttpHandler"/>: submit puts whole query sequences in the GET URL, so
    /// BLAST needs the long-URL GET→POST fallback and connection-reset retry just as much as
    /// E-utilities does (BK-9). <paramref name="timeout"/> is applied to the constructed client —
    /// without it a fresh <see cref="HttpClient"/> silently reverts to the default 100 s, which is
    /// how a caller-supplied <c>--timeout</c> can end up ignored (the CBioPortal Timeout lesson).
    /// Prefer this overload from the CLI; MCP keeps its shared-singleton overload.
    /// </summary>
    public static IBlastService CreateBlastService(HttpMessageHandler handler, TimeSpan? timeout = null) =>
        new BlastService(MakeClient(
            new NcbiHttpHandler(Environment.GetEnvironmentVariable("NCBI_API_KEY") ?? "", handler), timeout));

    /// <summary>
    /// Construct the ClinVar client. Like BLAST, ClinVar does not fit <c>ISequenceService</c>: it
    /// returns variant interpretations (clinical significance / conditions / coordinates), not
    /// fetchable sequences, and is the natural complement to <c>validate-mutation</c>. Exposed here
    /// so CLI and MCP cannot drift on construction. ClinVar hits the same E-utilities endpoint as
    /// <see cref="NcbiService"/>, so the <see cref="HttpMessageHandler"/> overload stacks
    /// <see cref="NcbiHttpHandler"/> for retry + API key.
    /// </summary>
    public static IClinVarService CreateClinVarService(HttpClient http) =>
        // Cannot retrofit a handler onto an existing HttpClient; ClinVar via this overload keeps
        // the caller's client as-is (no NCBI retry on this path). Prefer the handler overload.
        new ClinVarService(http);

    /// <inheritdoc cref="CreateClinVarService(HttpClient)"/>
    /// <remarks>Stacks <see cref="NcbiHttpHandler"/> on <paramref name="handler"/> for retry + API key.</remarks>
    public static IClinVarService CreateClinVarService(HttpMessageHandler handler) =>
        new ClinVarService(new HttpClient(
            new NcbiHttpHandler(Environment.GetEnvironmentVariable("NCBI_API_KEY") ?? "", handler)));
}
