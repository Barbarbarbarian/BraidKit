using System.Web;
using BraidKit.Core.DataSource;

namespace BraidKit.Tests.DataSource;

/// <summary>
/// Pure-structure tests for <see cref="BlastService"/>: URL composition, RID parsing, status parsing.
/// No network. Mirrors the existing convention that data-source services are exercised against
/// embedded sample text (NcbiService/EnsemblService have no network tests either).
/// </summary>
public class BlastServiceTests
{
    // ── BuildSubmitUrl ──

    [Fact]
    public void BuildSubmitUrl_ContainsAllRequiredParams()
    {
        var url = BlastService.BuildSubmitUrl(NewRequest(), "user@example.org");

        // Required NCBI params present, with the right CMD.
        Assert.Contains("CMD=Put", url);
        Assert.Contains("PROGRAM=blastp", url);
        Assert.Contains("DATABASE=nr", url);
        Assert.Contains("TOOL=BraidKit", url);
        Assert.Contains("EMAIL=user%40example.org", url);   // '@' must be URL-encoded
    }

    [Fact]
    public void BuildSubmitUrl_UrlEncodesQuery()
    {
        // A FASTA query contains newlines and '>'. Both must be percent-encoded so the request is a
        // single, well-formed query string.
        var query = ">q1\nMKTAYIAKQRQ\n";
        var url = BlastService.BuildSubmitUrl(NewRequest(query: query), "u@e.org");

        // The raw '>' and newline must not appear unescaped anywhere in the query portion.
        var queryPart = url[(url.IndexOf('?') + 1)..];
        Assert.DoesNotContain(">", queryPart);
        Assert.DoesNotContain("\n", queryPart);
        // And decoding it round-trips back to the original query value. Strip the "QUERY=" prefix
        // before decoding — UrlDecode operates on the value, not the key=value pair.
        var pairs = queryPart.Split('&');
        var queryPair = pairs.First(p => p.StartsWith("QUERY="));
        Assert.Equal(query, HttpUtility.UrlDecode(queryPair["QUERY=".Length..]));
    }

    [Fact]
    public void BuildSubmitUrl_IncludesOptionalParams()
    {
        var url = BlastService.BuildSubmitUrl(NewRequest(expect: 1e-5, hitlist: 10), "u@e.org");

        // ToString("0.######") renders 1e-5 as a plain decimal (no exponent), per .NET default
        // formatting for magnitudes ≥ 1e-6.
        Assert.Contains("EXPECT=0.00001", url);
        Assert.Contains("HITLIST_SIZE=10", url);
    }

    [Fact]
    public void BuildSubmitUrl_OmitsEmailWhenEmpty()
    {
        var url = BlastService.BuildSubmitUrl(NewRequest(), "");
        Assert.DoesNotContain("EMAIL=", url);
    }

    [Fact]
    public void BuildSubmitUrl_IncludesEntrezQueryWhenProvided()
    {
        var url = BlastService.BuildSubmitUrl(NewRequest(entrez: "Homo sapiens[Organism]"), "");
        Assert.Contains("ENTREZ_QUERY=", url);
    }

    [Fact]
    public void BuildSubmitUrl_OmitsEntrezQueryWhenNull()
    {
        var url = BlastService.BuildSubmitUrl(NewRequest(entrez: null), "");
        Assert.DoesNotContain("ENTREZ_QUERY=", url);
    }

    // ── BuildFetchUrl ──

    [Fact]
    public void BuildFetchUrl_ContainsRequiredParams()
    {
        var url = BlastService.BuildFetchUrl("ABC123", "user@example.org");

        Assert.Contains("CMD=Get", url);
        Assert.Contains("RID=ABC123", url);
        Assert.Contains("FORMAT_TYPE=Text", url);
        Assert.Contains("TOOL=BraidKit", url);
        Assert.Contains("EMAIL=user%40example.org", url);
    }

    [Fact]
    public void BuildFetchUrl_OmitsCountParams_RegressionGuard()
    {
        // Regression: an earlier version passed ALIGNMENTS=0 / DESCRIPTIONS=0 / HITLIST_SIZE=0 at
        // fetch time, which NCBI interprets as "emit zero alignments/descriptions/hits" — yielding
        // a bare parameter table with no results. Fetch must honour the counts set at submit time.
        var url = BlastService.BuildFetchUrl("ABC123", "");

        Assert.DoesNotContain("ALIGNMENTS=", url);
        Assert.DoesNotContain("DESCRIPTIONS=", url);
        Assert.DoesNotContain("HITLIST_SIZE=", url);
    }

    // ── ParseRid ──

    [Fact]
    public void ParseRid_ExtractsRidFromPutResponse()
    {
        // Realistic NCBI Put response — only the RID line matters.
        var body = """
            <?xml version="1.0"?>
            <!--
            QBLASTInfoBlock
            -->
            RID = ABC1234567-ENZ5W3T0001
            RTOE = 12
            """;
        Assert.Equal("ABC1234567-ENZ5W3T0001", BlastService.ParseRid(body));
    }

    [Fact]
    public void ParseRid_ToleratesVaryingWhitespace()
    {
        Assert.Equal("XYZ", BlastService.ParseRid("  RID = XYZ  \n"));
        Assert.Equal("XYZ", BlastService.ParseRid("RID=XYZ\n"));
    }

    [Fact]
    public void ParseRid_ReturnsNullWhenAbsent()
    {
        Assert.Null(BlastService.ParseRid("Status=FAILED\nNo RID here."));
        Assert.Null(BlastService.ParseRid(""));
    }

    [Fact]
    public void ParseRid_DoesNotMatchSubstringOfOtherLines()
    {
        // An unrelated line that happens to contain "RID =" but with leading text must not match.
        Assert.Null(BlastService.ParseRid("the RID = not-a-real-line"));
    }

    // ── ParseStatus ──

    [Theory]
    [InlineData("Status=WAITING", BlastStatus.Waiting)]
    [InlineData("Status=READY",   BlastStatus.Ready)]
    [InlineData("Status=FAILED",  BlastStatus.Failed)]
    [InlineData("Status=UNKNOWN", BlastStatus.Unknown)]
    public void ParseStatus_MapsKnownStatuses(string body, BlastStatus expected)
        => Assert.Equal(expected, BlastService.ParseStatus(body));

    [Fact]
    public void ParseStatus_ParsesFromFullBody()
    {
        var body = """
            <?xml version="1.0"?>
            <!--
            QBLASTInfoBlock
            -->
            RID = ABC1234567-ENZ5W3T0001
            Status=WAITING
            """;
        Assert.Equal(BlastStatus.Waiting, BlastService.ParseStatus(body));
    }

    [Fact]
    public void ParseStatus_UnknownToken_DefaultsToUnknown()
    {
        // NCBI invents new status strings occasionally; anything unmapped must not look like Ready.
        Assert.Equal(BlastStatus.Unknown, BlastService.ParseStatus("Status=QUEUING"));
    }

    [Fact]
    public void ParseStatus_NoStatusLine_DefaultsToUnknown()
        => Assert.Equal(BlastStatus.Unknown, BlastService.ParseStatus("garbage response"));

    // ── IsHtmlErrorResponse ──

    [Fact]
    public void IsHtmlErrorResponse_DetectsHtmlStatusPage()
    {
        // What NCBI returns when fetching an RID that is not READY (observed in real use).
        var htmlPage = """
            <!DOCTYPE html PUBLIC "-//W3C//DTD XHTML 1.0 Transitional//EN" "http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd">
            <html xmlns="http://www.w3.org/1999/xhtml" xml:lang="en" lang="en">
            <head><title>NCBI Blast:</title></head>
            <body>This RID is still running.</body>
            </html>
            """;
        Assert.True(BlastService.IsHtmlErrorResponse(htmlPage));
    }

    [Fact]
    public void IsHtmlErrorResponse_AllowsRealTextReport()
    {
        // A genuine Text report begins with a short QBlastInfo comment, then <PRE> plain text.
        // It must NOT be mistaken for an HTML error page — the alignment body lives in <PRE>.
        var textReport = """
            <p><!--
            QBlastInfoBegin
            	Status=READY
            QBlastInfoEnd
            --><p>
            <PRE>

            BLASTN 2.17.0+
            Reference: Altschul et al. (1997)...
            Query= example
            Length=81
            """;
        Assert.False(BlastService.IsHtmlErrorResponse(textReport));
    }

    [Fact]
    public void IsHtmlErrorResponse_ToleratesLeadingWhitespace()
    {
        // NCBI occasionally prepends whitespace/newlines before the doctype.
        Assert.True(BlastService.IsHtmlErrorResponse("\n\n  <!DOCTYPE html>"));
    }

    [Fact]
    public void IsHtmlErrorResponse_EmptyString_IsNotError()
        => Assert.False(BlastService.IsHtmlErrorResponse(""));

    // ── SubmitAsync: oversized query + RTOE placeholder (BK-11) ──

    [Fact]
    public async Task SubmitAsync_RejectsOversizedQuery_Locally()
    {
        // NCBI's transport accepts oversized queries and answers with the placeholder RID
        // "RTOE" — the caller then waits on a job that never existed. The pre-check refuses
        // before the round-trip, with the split advice.
        using var http = new HttpClient(new ExplodingHandler()); // would fail loudly if called
        var svc = new BlastService(http, "u@e.org");
        var request = NewRequest(query: new string('M', BlastService.MaxQueryChars + 1));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SubmitAsync(request));

        Assert.Contains("100,000", ex.Message);
        Assert.Contains("Split", ex.Message);
    }

    [Fact]
    public async Task SubmitAsync_RtoePlaceholder_ThrowsInsteadOfReturningFakeRid()
    {
        // What NCBI returns when the submission is rejected (observed with a 242,595-char
        // multi-FASTA: "RID: RTOE" looked like success until status returned UNKNOWN).
        var rejection = """
            <?xml version="1.0"?>
            <!--
            QBLASTInfoBlock
            -->
            RID = RTOE
            Message:100000
            """;
        using var http = new HttpClient(new StubHandler(_ => (System.Net.HttpStatusCode.OK, rejection)));
        var svc = new BlastService(http, "u@e.org");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SubmitAsync(NewRequest()));

        Assert.Contains("RTOE", ex.Message);
        Assert.Contains("100,000", ex.Message);
    }

    [Fact]
    public async Task SubmitAsync_NormalResponse_ReturnsRid()
    {
        // Regression companion: a normal Put response (RID + the legit RTOE seconds-estimate
        // line) must still parse to the real RID — the placeholder rejection must not
        // over-match the "RTOE = 12" line.
        var ok = """
            <?xml version="1.0"?>
            <!--
            QBLASTInfoBlock
            -->
            RID = ABC1234567-ENZ5W3T0001
            RTOE = 12
            """;
        using var http = new HttpClient(new StubHandler(_ => (System.Net.HttpStatusCode.OK, ok)));
        var svc = new BlastService(http, "u@e.org");

        Assert.Equal("ABC1234567-ENZ5W3T0001", await svc.SubmitAsync(NewRequest()));
    }

    // ── service ctor / factory wiring ──

    [Fact]
    public void ServiceFactory_CreateBlastService_ReturnsBlastService()
    {
        using var http = new HttpClient();
        var svc = ServiceFactory.CreateBlastService(http);
        Assert.IsType<BlastService>(svc);
    }

    /// <summary>Returns a fixed response body for any request; fails the test if reached.</summary>
    private sealed class ExplodingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new InvalidOperationException("network must not be reached by the pre-check");
    }

    /// <summary>Serves a fixed (status, body) pair for every request.</summary>
    private sealed class StubHandler(Func<Uri, (System.Net.HttpStatusCode Code, string Body)> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (code, body) = respond(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    // ── helpers ──

    private static BlastRequest NewRequest(
        string query = "MKTAYIAKQRQISFVKSHFSRQLEERLGLIEVQ",
        string program = "blastp",
        string database = "nr",
        double expect = 10.0,
        int hitlist = 50,
        string? entrez = null)
        => new()
        {
            Program = program,
            Database = database,
            Query = query,
            Expect = expect,
            HitlistSize = hitlist,
            EntrezQuery = entrez,
        };
}
