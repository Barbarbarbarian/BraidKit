using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace BraidKit.Core.DataSource;

/// <summary>
/// NCBI BLAST Common URL API client (single endpoint <c>https://blast.ncbi.nlm.nih.gov/Blast.cgi</c>,
/// driven by the <c>CMD</c> param). Implements the async job model: <c>SubmitAsync</c> returns an
/// RID, <c>GetStatusAsync</c> polls, <c>FetchAsync</c> retrieves the formatted report.
///
/// Caller responsibilities (NCBI policy — see https://blast.ncbi.nlm.nih.gov/doc/blast-help/developerinfo.html):
///  - Every call carries <c>TOOL=BraidKit</c> and <c>EMAIL</c> (required by NCBI). Set the email via
///    <c>BRAIDKIT_BLAST_EMAIL</c> env var or the constructor.
///  - Poll no single RID more often than once per minute. THIS SERVICE DOES NOT THROTTLE — the
///    scheduling is the caller's job (CLI user / AI Agent). Staying stateless means an RID survives
///    across processes and context compaction.
///  - Soft quota: ~100 searches per 24h per IP.
/// </summary>
public sealed class BlastService : IBlastService
{
    private const string BlastUrl = "https://blast.ncbi.nlm.nih.gov/Blast.cgi";
    private const string DefaultTool = "BraidKit";
    private const string EnvEmail = "BRAIDKIT_BLAST_EMAIL";

    /// <summary>NCBI's hard per-request QUERY limit (MAX_QUERY_LEN). Oversized submissions are
    /// accepted at the transport level but rejected with the placeholder RID "RTOE" — check up
    /// front so the caller gets the split advice instead of a fake RID (BK-11).</summary>
    public const int MaxQueryChars = 100_000;

    // NCBI's error placeholder: a rejected Put returns "RID = RTOE" instead of a request ID.
    // (Not to be confused with the legitimate "RTOE = 12" line — Request Time Of Execution —
    // that accompanies every successful Put; the anchored RID regex keeps them apart.)
    private const string ErrorRid = "RTOE";

    // NCBI's Put response body embeds the RID on its own line:
    //   RID = ABC1234567-XXXX-YYYY
    // We anchor at line start (Multiline ^) but tolerate leading/trailing whitespace on that line,
    // and capture the first non-space token after '='. Anchoring prevents false matches on prose
    // like "the RID = ...".
    private static readonly Regex RidPattern = new(@"(?m)^\s*RID\s*=\s*(\S+)",
        RegexOptions.Compiled);

    // Status responses look like:
    //   Status=WAITING    /    Status=READY    /    Status=UNKNOWN    /    Status=FAILED
    private static readonly Regex StatusPattern = new(@"Status\s*=\s*(\w+)",
        RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly string _email;

    /// <param name="http">Caller owns the lifecycle (CLI: per-call; MCP: shared singleton).</param>
    public BlastService(HttpClient http) : this(http, Environment.GetEnvironmentVariable(EnvEmail) ?? "") { }

    /// <summary>Testable constructor that lets the caller inject the contact email explicitly.</summary>
    public BlastService(HttpClient http, string email)
    {
        _http = http;
        _email = email ?? "";
    }

    public async Task<string> SubmitAsync(BlastRequest request, CancellationToken ct = default)
    {
        // Fail fast, locally: NCBI's transport accepts oversized queries and rejects them with the
        // placeholder RID "RTOE" — from the caller's side that looks exactly like success until
        // status returns UNKNOWN. Better to refuse before the round-trip (BK-11).
        if (request.Query.Length > MaxQueryChars)
            throw new InvalidOperationException(
                $"Query is {request.Query.Length:N0} characters — NCBI's per-request limit is {MaxQueryChars:N0}. " +
                "Split multi-FASTA input into batches under the limit and submit each separately.");

        var url = BuildSubmitUrl(request, _email);
        string body;
        try
        {
            body = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.RequestUriTooLong)
        {
            // Middle zone (BK-11): queries over the server's GET-URL limit (~8 KB) but under the
            // 100 KB QUERY limit can no longer ride the POST fallback (blast POST submissions
            // never progress). Explain the situation instead of surfacing a bare 414.
            throw new InvalidOperationException(
                $"Query is {request.Query.Length:N0} characters — over the GET submission's URL limit (~8 KB) but under " +
                $"NCBI's {MaxQueryChars:N0}-character QUERY limit. POST submission is disabled pending NCBI-side " +
                "investigation (BK-11: POST-submitted jobs never leave the queue). Split the query into smaller batches.",
                ex);
        }
        var rid = ParseRid(body);
        if (rid == ErrorRid)
            throw new InvalidOperationException(
                "NCBI rejected the submission (placeholder RID \"RTOE\" instead of a request ID). " +
                $"Most common cause: QUERY over the {MaxQueryChars:N0}-character limit (this one: {request.Query.Length:N0}). " +
                "Also check program/database names.");
        if (rid is null)
            throw new InvalidOperationException(
                "NCBI did not return an RID. The submission may have been rejected (bad program/database, " +
                "rate limit, or service maintenance). Raw response prefix: " +
                body.Length + " chars, starts: " + body[..Math.Min(200, body.Length)]);
        return rid;
    }

    public async Task<BlastStatus> GetStatusAsync(string rid, CancellationToken ct = default)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["CMD"] = "Get",
            ["RID"] = rid,
            ["FORMAT_OBJECT"] = "SearchInfo",
            ["TOOL"] = DefaultTool,
        };
        if (!string.IsNullOrEmpty(_email)) queryParams["EMAIL"] = _email;

        var url = UrlBuilder.Build(BlastUrl, queryParams);
        var body = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
        return ParseStatus(body);
    }

    public async Task<string> FetchAsync(string rid, CancellationToken ct = default)
    {
        // NCBI's default format for CMD=Get is the human-readable Text report. We pass it through
        // verbatim — callers (CLI/MCP) handle truncation and presentation.
        var url = BuildFetchUrl(rid, _email);
        var body = await _http.GetStringAsync(url, ct).ConfigureAwait(false);

        // Guard: when an RID is fetched before it is READY (or after it has expired), NCBI returns
        // an HTML status page instead of a Text report. Surface that as a clear error rather than
        // passing a wall of HTML markup through to the caller. This was found in real use —
        // blast-status can lag the actual state, so checking status first would not catch every
        // case (TOCTOU); the response-content check is authoritative.
        if (IsHtmlErrorResponse(body))
        {
            throw new InvalidOperationException(
                $"No Text report for RID {rid}. The job may still be running, may have expired, " +
                $"or the RID is invalid. Check status with blast-status first.");
        }
        return body;
    }

    // ── public testable helpers (no InternalsVisibleTo in this repo, so public is the test seam) ──

    /// <summary>
    /// Build the CMD=Put submission URL. Extracted as a pure function so tests can verify the param
    /// set and URL-encoding without an HttpClient.
    /// </summary>
    public static string BuildSubmitUrl(BlastRequest request, string email)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["CMD"] = "Put",
            ["PROGRAM"] = request.Program,
            ["DATABASE"] = request.Database,
            ["QUERY"] = request.Query,
            ["EXPECT"] = request.Expect.ToString("0.######"),
            ["HITLIST_SIZE"] = request.HitlistSize.ToString(),
            ["ALIGNMENTS"] = request.Alignments.ToString(),
            ["DESCRIPTIONS"] = request.Descriptions.ToString(),
            ["TOOL"] = DefaultTool,
        };
        if (!string.IsNullOrEmpty(email)) queryParams["EMAIL"] = email;
        if (!string.IsNullOrEmpty(request.EntrezQuery)) queryParams["ENTREZ_QUERY"] = request.EntrezQuery;
        return UrlBuilder.Build(BlastUrl, queryParams);
    }

    /// <summary>
    /// Extract the RID from a Put response body. Returns null if no RID line is present.
    /// </summary>
    public static string? ParseRid(string body)
    {
        var m = RidPattern.Match(body);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// Build the CMD=Get fetch URL. Extracted as a pure function so tests can verify it does NOT
    /// carry ALIGNMENTS/DESCRIPTIONS/HITLIST_SIZE — passing those as "0" (a prior bug) made NCBI
    /// emit a bare parameter table with zero alignments. Fetch must honour the counts requested at
    /// submit time; overriding here silently drops the results.
    /// </summary>
    public static string BuildFetchUrl(string rid, string email)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["CMD"] = "Get",
            ["RID"] = rid,
            ["FORMAT_TYPE"] = "Text",
            ["TOOL"] = DefaultTool,
        };
        if (!string.IsNullOrEmpty(email)) queryParams["EMAIL"] = email;
        return UrlBuilder.Build(BlastUrl, queryParams);
    }

    /// <summary>
    /// Parse <c>Status=...</c> from a SearchInfo response. Maps to the <see cref="BlastStatus"/> enum;
    /// anything NCBI returns that we don't recognise is treated as <see cref="BlastStatus.Unknown"/>
    /// (the safe "don't fetch yet" default).
    /// </summary>
    public static BlastStatus ParseStatus(string body)
    {
        var m = StatusPattern.Match(body);
        if (!m.Success) return BlastStatus.Unknown;
        return m.Groups[1].Value.ToUpperInvariant() switch
        {
            "WAITING" => BlastStatus.Waiting,
            "READY" => BlastStatus.Ready,
            "FAILED" => BlastStatus.Failed,
            _ => BlastStatus.Unknown,
        };
    }

    /// <summary>
    /// Detect whether a CMD=Get response is an HTML status/error page rather than a Text BLAST
    /// report. When an RID is fetched before it is READY, has expired, or is invalid, NCBI returns a
    /// full HTML document (starting with &lt;!DOCTYPE html&gt;) instead of the requested Text report.
    /// A genuine Text report never begins with an HTML doctype — it is plain text (optionally with
    /// some inline &lt;p&gt;/&lt;PRE&gt; tags but no document-level markup).
    /// </summary>
    public static bool IsHtmlErrorResponse(string body)
    {
        if (string.IsNullOrEmpty(body)) return false;
        // Real Text reports are preceded by at most a short QBlastInfo <p> comment; an HTML
        // document-type declaration only appears on the status/error page. Match case-insensitively
        // and tolerate leading whitespace. Check only the first 512 chars — a report's body proper
        // is large, and the doctype (if present) is always at the very top.
        var prefix = body.Length > 512 ? body[..512] : body;
        return prefix.AsSpan().TrimStart().StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);
    }
}
