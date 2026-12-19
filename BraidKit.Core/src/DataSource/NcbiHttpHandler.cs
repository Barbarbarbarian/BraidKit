using System.Net;
using System.Text;

namespace BraidKit.Core.DataSource;

/// <summary>
/// <see cref="DelegatingHandler"/> for NCBI endpoints (E-utilities + BLAST URL API) that does
/// cross-cutting transport work no individual service should have to implement:
///
/// <list type="bullet">
/// <item><b>API key injection</b> (E-utilities only): appends <c>api_key=...</c> to every
/// eutils.ncbi.nlm.nih.gov query string when <c>NCBI_API_KEY</c> is set. NCBI uses a query
/// parameter (not a header), and the key raises the rate limit from 3 req/s to 10 req/s.
/// Mirrors the <c>BRAIDKIT_BLAST_EMAIL</c> env-var pattern.</item>
/// <item><b>Exponential backoff retry</b> (both hosts): retries 429 (rate limited), 5xx (server
/// errors) and connection-layer failures (<see cref="HttpRequestException"/>/<see cref="IOException"/> —
/// e.g. a middlebox resetting TLS on URLs it dislikes) up to <see cref="MaxRetries"/> times with
/// exponential delays (1s → 2s → 4s). 4xx other than 429 are not retried. Modelled on gget's
/// <c>_retry_with_exponential_backoff</c>.</item>
/// <item><b>GET→POST fallback (E-utilities only)</b>: some networks kill long GET URLs at the
/// connection layer (2026-12-18 measurement: TLS reset above ~350 chars, BK-9). When the URL
/// reaches <see cref="PostFallbackUrlLength"/>, or when a GET attempt dies with a
/// connection-layer failure, the request is re-sent as POST with the query string moved into a
/// form-urlencoded body — NCBI documents POST support for exactly this case.
/// <b>Deliberately NOT applied to blast.ncbi.nlm.nih.gov</b> (BK-11): POST-submitted BLAST jobs
/// were observed to sit in WAITING forever (3/3 via curl AND our conversion) while GET
/// submissions complete in 1-2 minutes — the blast host keeps retry-only treatment until that
/// is root-caused.</item>
/// </list>
///
/// Non-NCBI hosts pass through untouched. The handler respects the "don't mutate the shared
/// HttpClient" rule established by the CBioPortal Timeout incident (handlers compose per-request
/// without polluting shared configuration).
/// </summary>
public sealed class NcbiHttpHandler : DelegatingHandler
{
    private const string EnvApiKey = "NCBI_API_KEY";
    private const string EutilsHost = "eutils.ncbi.nlm.nih.gov";
    private const string BlastHost = "blast.ncbi.nlm.nih.gov";

    private readonly string _apiKey;

    /// <summary>Default retry policy: 3 attempts (initial + 2 retries), 1s → 2s → 4s backoff.</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>Initial delay before the first retry. Doubles on each subsequent retry.</summary>
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// GET requests whose full URL length reaches this value are re-sent as POST (query string
    /// moved into the form body). Default 300 stays below the ~350-char middlebox kill point
    /// measured in BK-9 and below NCBI's own "use POST above ~500 chars" guidance.
    /// </summary>
    public int PostFallbackUrlLength { get; init; } = 300;

    /// <summary>
    /// Reads <c>NCBI_API_KEY</c> from the environment. Uses the platform default
    /// (<see cref="HttpClientHandler"/>) as the inner handler.
    /// </summary>
    public NcbiHttpHandler() : this(Environment.GetEnvironmentVariable(EnvApiKey) ?? "") { }

    /// <summary>Testable constructor that injects the API key explicitly (bypasses env var).</summary>
    public NcbiHttpHandler(string apiKey) : this(apiKey, new HttpClientHandler()) { }

    /// <summary>Testable constructor that also injects the inner handler (for mock-based tests).</summary>
    public NcbiHttpHandler(string apiKey, HttpMessageHandler innerHandler)
    {
        _apiKey = apiKey ?? "";
        InnerHandler = innerHandler;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Only NCBI endpoints get the transport treatment. Other hosts pass straight through.
        var host = request.RequestUri?.Host;
        var isEutils = string.Equals(host, EutilsHost, StringComparison.OrdinalIgnoreCase);
        var isBlast = string.Equals(host, BlastHost, StringComparison.OrdinalIgnoreCase);
        if (!isEutils && !isBlast)
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        // api_key is an E-utilities concept; BLAST requests don't carry it.
        var outgoing = isEutils ? WithApiKey(request) : request;
        // POST fallback is eutils-only: blast POST submissions never leave the queue (BK-11).
        var asPost = isEutils && outgoing.Method == HttpMethod.Get &&
                     outgoing.RequestUri!.AbsoluteUri.Length >= PostFallbackUrlLength;
        var delay = InitialDelay;

        for (var attempt = 0; ; attempt++)
        {
            // A POST request cannot be re-sent (its content stream is consumed), so materialize
            // each attempt separately. Plain GETs are safe to re-send unchanged.
            var attemptRequest = asPost && outgoing.Method == HttpMethod.Get
                ? ToPost(outgoing)
                : outgoing;

            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(attemptRequest, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // An inner timeout (not the caller's token): retryable transient failure.
                if (attempt >= MaxRetries) throw;
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay *= 2;
                continue;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                // Connection-layer failure — the signature of a middlebox killing the request
                // (TLS reset on long URLs, BK-9). Retry; on eutils, escalate GET to POST (moving
                // the parameters out of the URL is the documented workaround). Blast retries as
                // GET — its POST path is off pending BK-11 root-cause.
                if (attempt >= MaxRetries) throw;
                if (isEutils) asPost = outgoing.Method == HttpMethod.Get;
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay *= 2;
                continue;
            }

            if (IsRetryable(response.StatusCode) && attempt < MaxRetries)
            {
                response.Dispose();
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay *= 2;
                continue;
            }

            return response;
        }
    }

    private static bool IsRetryable(HttpStatusCode code) =>
        code == HttpStatusCode.TooManyRequests /* 429 */ ||
        ((int)code >= 500 && (int)code <= 599); // 5xx

    /// <summary>
    /// Returns a clone of <paramref name="request"/> with <c>api_key=...</c> appended to the query
    /// string (only when an API key is configured and not already present). HTTP requests are
    /// immutable and cannot be reused across sends, so we must clone for the retry loop.
    /// </summary>
    private HttpRequestMessage WithApiKey(HttpRequestMessage request)
    {
        if (string.IsNullOrEmpty(_apiKey)) return request;

        var builder = new UriBuilder(request.RequestUri!);
        var query = builder.Query.TrimStart('?');
        // Don't double-add if a previous layer already attached an api_key.
        if (query.Contains("api_key=", StringComparison.OrdinalIgnoreCase))
            return request;

        builder.Query = string.IsNullOrEmpty(query)
            ? $"api_key={Uri.EscapeDataString(_apiKey)}"
            : $"{query}&api_key={Uri.EscapeDataString(_apiKey)}";

        var clone = new HttpRequestMessage(request.Method, builder.Uri);
        // Copy content (if any) — the retry path may re-send, and content streams must be re-readable.
        // For NCBI GET requests (the common case) there is no content, so this is usually a no-op.
        if (request.Content is not null)
            clone.Content = request.Content;
        foreach (var header in request.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return clone;
    }

    /// <summary>
    /// Converts a GET into a POST with the (already URL-encoded) query string moved verbatim into
    /// a form-urlencoded body. Percent-encoding is shared between query strings and form bodies,
    /// so no re-encoding is needed. NCBI documents POST for both E-utilities and Blast.cgi.
    /// </summary>
    private static HttpRequestMessage ToPost(HttpRequestMessage request)
    {
        var builder = new UriBuilder(request.RequestUri!) { Query = null };
        var post = new HttpRequestMessage(HttpMethod.Post, builder.Uri);
        var query = request.RequestUri!.Query.TrimStart('?');
        if (!string.IsNullOrEmpty(query))
            post.Content = new StringContent(query, Encoding.UTF8, "application/x-www-form-urlencoded");
        foreach (var header in request.Headers)
            post.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return post;
    }
}
