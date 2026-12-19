using System.Net;
using System.Text;
using BraidKit.Core.DataSource;

namespace BraidKit.Tests.DataSource;

/// <summary>
/// Transport-level tests for <see cref="NcbiHttpHandler"/>'s GET→POST fallback (BK-9): some
/// networks reset TLS on long GET URLs (~350 chars measured), so the handler must move the query
/// string into a form body — proactively above <see cref="NcbiHttpHandler.PostFallbackUrlLength"/>
/// and reactively when a GET dies with a connection-layer failure. These tests exercise the
/// handler directly (unlike the service-level tests in <see cref="DataSourceServiceTests"/>) so
/// they can assert on method + body, not just URIs.
/// </summary>
public class NcbiHttpHandlerTests
{
    private const string ESearchBase = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esearch.fcgi";

    private static string LongSearchUrl(int targetLength) =>
        // db + a term long enough to push the full URL past the fallback threshold.
        $"{ESearchBase}?db=nucleotide&term={new string('a', Math.Max(10, targetLength - ESearchBase.Length - 100))}";

    [Fact]
    public async Task Long_Get_Url_Is_Converted_To_Post()
    {
        var url = LongSearchUrl(400);
        using var stub = new RecordingHandler(_ => Ok("ok"));
        using var http = new HttpClient(new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        await http.GetStringAsync(url);

        var observed = Assert.Single(stub.ObservedRequests);
        Assert.Equal(HttpMethod.Post, observed.Method);
        // Parameters moved out of the URL into the form body, verbatim.
        Assert.DoesNotContain("term=", observed.Uri.Query);
        Assert.Contains("db=nucleotide", observed.Body);
        Assert.Contains("term=", observed.Body);
    }

    [Fact]
    public async Task Short_Get_Url_Stays_Get()
    {
        using var stub = new RecordingHandler(_ => Ok("ok"));
        using var http = new HttpClient(new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        await http.GetStringAsync($"{ESearchBase}?db=nucleotide&term=tp53");

        var observed = Assert.Single(stub.ObservedRequests);
        Assert.Equal(HttpMethod.Get, observed.Method);
        Assert.Null(observed.Body);
        Assert.Contains("term=tp53", observed.Uri.Query);
    }

    [Fact]
    public async Task Post_Conversion_Preserves_Api_Key()
    {
        var url = LongSearchUrl(400);
        using var stub = new RecordingHandler(_ => Ok("ok"));
        using var http = new HttpClient(
            new NcbiHttpHandler("test-key-123", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        await http.GetStringAsync(url);

        var observed = Assert.Single(stub.ObservedRequests);
        // api_key was injected into the query first, then the whole query moved into the body —
        // the key must survive the conversion (NCBI accepts it as a POST body param).
        Assert.Contains("api_key=test-key-123", observed.Body);
    }

    [Fact]
    public async Task Blast_Host_Long_Url_Stays_Get_No_Api_Key()
    {
        // BlastService puts whole query sequences in the GET URL — but the POST fallback must NOT
        // apply to blast.ncbi.nlm.nih.gov (BK-11): POST-submitted BLAST jobs sit in WAITING
        // forever (observed 3/3 via curl and via this conversion), while GET submissions complete.
        // Blast keeps retry-only treatment; also never injects an api_key (eutils-only credential).
        var longBlastUrl =
            "https://blast.ncbi.nlm.nih.gov/Blast.cgi?CMD=Put&PROGRAM=blastn&DATABASE=nt&QUERY=" +
            new string('A', 400);
        using var stub = new RecordingHandler(_ => Ok("RID=123"));
        using var http = new HttpClient(
            new NcbiHttpHandler("test-key-123", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        await http.GetStringAsync(longBlastUrl);

        var observed = Assert.Single(stub.ObservedRequests);
        Assert.Equal(HttpMethod.Get, observed.Method);
        Assert.Null(observed.Body);
        Assert.DoesNotContain("api_key", observed.Uri.Query);
    }

    [Fact]
    public async Task Blast_Host_Connection_Failure_Retries_As_Get_Without_Escalation()
    {
        // A transient connection failure on a blast GET must retry — but as GET, never escalating
        // to POST (the blast POST path is off pending BK-11 root-cause).
        var url = "https://blast.ncbi.nlm.nih.gov/Blast.cgi?CMD=Put&PROGRAM=blastn&DATABASE=nt&QUERY=ACGT";
        using var stub = new RecordingHandler(attempt =>
            attempt == 1 ? null : Ok("RID=123"));
        using var http = new HttpClient(new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        var body = await http.GetStringAsync(url);

        Assert.Equal("RID=123", body);
        Assert.Equal(2, stub.ObservedRequests.Count);
        Assert.All(stub.ObservedRequests, o => Assert.Equal(HttpMethod.Get, o.Method));
    }

    [Fact]
    public async Task Connection_Failure_On_Get_Escalates_To_Post_And_Retries()
    {
        // The middlebox kill manifests as a connection-layer exception, not an HTTP status. The
        // handler must retry it — and escalate the still-short GET to POST, because moving the
        // parameters out of the URL is the documented workaround for exactly this failure.
        var url = $"{ESearchBase}?db=nucleotide&term=tp53";
        using var stub = new RecordingHandler(attempt =>
            attempt == 1 ? null : Ok("ok"));
        using var http = new HttpClient(new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        var body = await http.GetStringAsync(url);

        Assert.Equal("ok", body);
        Assert.Equal(2, stub.ObservedRequests.Count);
        Assert.Equal(HttpMethod.Get, stub.ObservedRequests[0].Method);
        Assert.Equal(HttpMethod.Post, stub.ObservedRequests[1].Method);
        Assert.Contains("term=tp53", stub.ObservedRequests[1].Body);
    }

    [Fact]
    public async Task Connection_Failure_Persists_After_Retries_Throws()
    {
        // If every attempt dies at the connection layer, surface the failure instead of hiding it
        // behind a fake success — the caller must be able to tell "network is broken" from "no hits".
        using var stub = new RecordingHandler(_ => null);
        using var http = new HttpClient(new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync($"{ESearchBase}?db=nucleotide&term=tp53"));

        // 1 initial + MaxRetries (3) retries.
        Assert.Equal(4, stub.ObservedRequests.Count);
    }

    [Fact]
    public async Task Converted_Post_Is_Replayed_With_Intact_Body_On_429()
    {
        // A POST's content stream is consumed on send, so the retry loop must rebuild the request
        // rather than re-send a spent one. First (POST) attempt is rate-limited; the second must
        // still carry the full form body.
        var url = LongSearchUrl(400);
        using var stub = new RecordingHandler(attempt =>
            attempt == 1 ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) : Ok("ok"));
        using var http = new HttpClient(new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        var body = await http.GetStringAsync(url);

        Assert.Equal("ok", body);
        Assert.Equal(2, stub.ObservedRequests.Count);
        Assert.All(stub.ObservedRequests, o => Assert.Equal(HttpMethod.Post, o.Method));
        Assert.Equal(stub.ObservedRequests[0].Body, stub.ObservedRequests[1].Body);
    }

    [Fact]
    public async Task Non_Ncbi_Host_Passes_Through_Unchanged()
    {
        // Long URL on a foreign host: no POST conversion, no retries, no api_key — the handler's
        // treatment is scoped to NCBI endpoints only.
        var longUrl = $"https://rest.ensembl.org/lookup/symbol/homo_sapiens/BRCA1?expand=1&x={new string('b', 400)}";
        using var stub = new RecordingHandler(_ => Ok("{}"));
        using var http = new HttpClient(
            new NcbiHttpHandler("test-key-123", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) });

        await http.GetStringAsync(longUrl);

        var observed = Assert.Single(stub.ObservedRequests);
        Assert.Equal(HttpMethod.Get, observed.Method);
        Assert.Null(observed.Body);
        Assert.DoesNotContain("api_key", observed.Uri.Query);
    }

    // ── test seams ──

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/plain"),
    };

    /// <summary>
    /// Captures method + URI + body of every request it sees. Responds via <paramref name="respond"/>;
    /// a null return simulates a connection-layer failure (the middlebox TLS-reset signature).
    /// </summary>
    private sealed class RecordingHandler(Func<int, HttpResponseMessage?> respond) : HttpMessageHandler
    {
        public sealed record Observed(HttpMethod Method, Uri Uri, string? Body);

        public List<Observed> ObservedRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            ObservedRequests.Add(new Observed(request.Method, request.RequestUri!, body));
            var response = respond(ObservedRequests.Count);
            if (response is not null) return response;
            throw new HttpRequestException("simulated connection reset");
        }
    }
}
