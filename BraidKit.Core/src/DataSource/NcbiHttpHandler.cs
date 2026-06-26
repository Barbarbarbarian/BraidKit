using System.Net;
using System.Net.Http.Headers;

namespace BraidKit.Core.DataSource;

/// <summary>
/// <see cref="DelegatingHandler"/> for NCBI E-utilities (eutils.ncbi.nlm.nih.gov) that does two
/// cross-cutting things no individual service should have to implement:
///
/// <list type="bullet">
/// <item><b>API key injection</b>: appends <c>api_key=...</c> to every E-utilities query string
/// when <c>NCBI_API_KEY</c> is set. NCBI uses a query parameter (not a header), and the key raises
/// the rate limit from 3 req/s to 10 req/s. Mirrors the <c>BRAIDKIT_BLAST_EMAIL</c> env-var pattern.</item>
/// <item><b>Exponential backoff retry</b>: retries 429 (rate limited) and 5xx (server errors) up to
/// <see cref="MaxRetries"/> times with exponential delays (1s → 2s → 4s). 4xx other than 429 are not
/// retried (they are client errors that retrying won't fix). Modelled on gget's
/// <c>_retry_with_exponential_backoff</c> (gget_virus.py:337).</item>
/// </list>
///
/// Non-NCBI hosts pass through untouched. The handler respects the "don't mutate the shared
/// HttpClient" rule established by the CBioPortal Timeout incident (handlers compose per-request
/// without polluting shared configuration).
/// </summary>
public sealed class NcbiHttpHandler : DelegatingHandler
{
    private const string EnvApiKey = "NCBI_API_KEY";
    private const string NcbiHost = "eutils.ncbi.nlm.nih.gov";

    private readonly string _apiKey;

    /// <summary>Default retry policy: 3 attempts (initial + 2 retries), 1s → 2s → 4s backoff.</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>Initial delay before the first retry. Doubles on each subsequent retry.</summary>
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);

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
        // Only NCBI E-utilities get the API key + retry treatment. Other hosts pass straight through.
        var isNcbi = string.Equals(request.RequestUri?.Host, NcbiHost, StringComparison.OrdinalIgnoreCase);
        if (!isNcbi)
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var outgoing = WithApiKey(request);
        var delay = InitialDelay;

        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(outgoing, cancellationToken).ConfigureAwait(false);
            }
            // Cancellation is the caller's decision, not a retryable failure — propagate immediately.
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // An inner timeout (not the caller's token): treat as retryable transient failure.
                if (attempt >= MaxRetries) throw;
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
}
