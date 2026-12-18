using System.Net;
using BraidKit.Core.DataSource;

namespace BraidKit.Tests.DataSource;

/// <summary>
/// A minimal HttpMessageHandler that returns canned responses keyed by the request URL,
/// so the DataSource services can be tested offline.
/// </summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<Uri, (HttpStatusCode code, string body)> _respond;
    public StubHandler(Func<Uri, (HttpStatusCode, string)> respond) => _respond = respond;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var (code, body) = _respond(request.RequestUri!);
        var resp = new HttpResponseMessage(code) { Content = new StringContent(body) };
        resp.Content.Headers.ContentType = new("application/json");
        return Task.FromResult(resp);
    }
}

/// <summary>
/// Stub that records every request URI it sees and can vary its response by call index.
/// Used to test retry logic in <see cref="NcbiHttpHandler"/>: the first call returns a transient
/// failure (429/5xx), a later call returns 200, and the test asserts the caller eventually saw
/// success after N attempts. Exposes <see cref="Requests"/> for API-key-injection assertions.
/// </summary>
internal sealed class CountingStubHandler : HttpMessageHandler
{
    private readonly Func<int, Uri, (HttpStatusCode code, string body)> _respond;
    public List<Uri> Requests { get; } = [];
    public int CallCount => Requests.Count;

    public CountingStubHandler(Func<int, Uri, (HttpStatusCode, string)> respondByIndex) => _respond = respondByIndex;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var idx = Requests.Count;
        Requests.Add(request.RequestUri!);
        var (code, body) = _respond(idx, request.RequestUri!);
        var resp = new HttpResponseMessage(code) { Content = new StringContent(body) };
        resp.Content.Headers.ContentType = new("application/json");
        return Task.FromResult(resp);
    }
}

public class NcbiServiceTests
{
    [Fact]
    public async Task FetchSequence_FastaContainingWordError_IsAccepted()
    {
        // A legitimate FASTA whose header contains the literal word "Error" must not be
        // dropped (the old text.Contains("Error") heuristic discarded it).
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("efetch.fcgi"))
                return (HttpStatusCode.OK, ">gi|Error_prone_locus\nATGCATGC\n");
            return (HttpStatusCode.OK,
                """{"result":{"uids":["1"],"1":{"accessionversion":"X","title":"t","slen":8,"moltype":"DNA"}}}""");
        }));
        var svc = new NcbiService(http);
        var rec = await svc.FetchSequenceAsync("X");
        Assert.NotNull(rec);
        Assert.Equal("ATGCATGC", rec!.Sequence);
    }

    [Fact]
    public async Task FetchSequence_NonFastaErrorPage_ReturnsNull()
    {
        // A non-FASTA error page (no '>' header, no "Error" word) must return null, not be
        // stitched into a garbage sequence.
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("efetch.fcgi"))
                return (HttpStatusCode.OK, "<html>Page not found</html>");
            return (HttpStatusCode.OK, """{"result":{"uids":[]}}""");
        }));
        var svc = new NcbiService(http);
        var rec = await svc.FetchSequenceAsync("X");
        Assert.Null(rec);
    }

    // --- NcbiHttpHandler: retry + API-key injection (task 1) ---

    private const string ESearchHitJson =
        """{"esearchresult":{"count":"1","idlist":["1"]}}""";
    private const string ESummaryHitJson =
        """{"result":{"uids":["1"],"1":{"accessionversion":"NM_1","title":"t","slen":8,"moltype":"mRNA"}}}""";

    [Fact]
    public async Task NcbiHttpHandler_Retries_On_429_Then_Succeeds()
    {
        // NCBI rate-limits with 429; NcbiHttpHandler should retry and eventually see the 200.
        // The first two esearch calls return 429, the third succeeds; esummary always succeeds
        // (it's only reached after esearch returns a 200). Tracking esearch retries separately
        // isolates the retry behaviour from the rest of the SearchAsync pipeline.
        var esearchCall = 0;
        var stub = new CountingStubHandler((_, uri) =>
        {
            if (uri.AbsoluteUri.Contains("esearch"))
            {
                esearchCall++;
                return esearchCall <= 2
                    ? (HttpStatusCode.TooManyRequests, "rate limited")
                    : (HttpStatusCode.OK, ESearchHitJson);
            }
            return (HttpStatusCode.OK, ESummaryHitJson);
        });
        var handler = new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) };
        var svc = new NcbiService(new HttpClient(handler));

        var result = await svc.SearchAsync(new SeqSearchRequest { Query = "tp53", Database = "ncbi", MaxResults = 1 });

        Assert.Equal(1, result.TotalCount);
        // esearch was attempted 3 times (2 retries + 1 success) — proves the retry fired.
        Assert.Equal(3, esearchCall);
    }

    [Fact]
    public async Task NcbiHttpHandler_Does_Not_Retry_On_4xx()
    {
        // 400 Bad Request is a client error — retrying won't help. The handler must surface it
        // immediately rather than burning retry budget. NcbiService will see a non-200 and throw,
        // which is the correct behaviour (caller's query was malformed).
        var stub = new CountingStubHandler((_, _) => (HttpStatusCode.BadRequest, "bad query"));
        var handler = new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) };
        var svc = new NcbiService(new HttpClient(handler));

        // NcbiService.GetFromJsonAsync throws on non-2xx — the 400 must propagate, not be retried.
        await Assert.ThrowsAnyAsync<Exception>(() => svc.SearchAsync(
            new SeqSearchRequest { Query = "bad", Database = "ncbi", MaxResults = 1 }));

        // Exactly one call — no retries on 4xx.
        Assert.Equal(1, stub.CallCount);
    }

    [Fact]
    public async Task NcbiHttpHandler_Injects_Api_Key_When_Set()
    {
        // When NcbiHttpHandler is constructed with an API key, every E-utilities request URL must
        // gain an api_key=... query param. Non-NCBI hosts would be left alone, but here all traffic
        // goes to eutils so every observed request should carry the key.
        var stub = new CountingStubHandler((_, uri) => (HttpStatusCode.OK,
            uri.AbsoluteUri.Contains("esearch") ? ESearchHitJson : ESummaryHitJson));
        var handler = new NcbiHttpHandler("test-key-123", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) };
        var svc = new NcbiService(new HttpClient(handler));

        await svc.SearchAsync(new SeqSearchRequest { Query = "tp53", Database = "ncbi", MaxResults = 1 });

        Assert.NotEmpty(stub.Requests);
        Assert.All(stub.Requests, uri =>
            Assert.Contains("api_key=test-key-123", uri.Query));
    }

    [Fact]
    public async Task NcbiHttpHandler_No_Api_Key_Leaves_Url_Unchanged()
    {
        // With no key, the handler must not touch the URL — preserves existing behaviour for users
        // who haven't set NCBI_API_KEY (the common case).
        var stub = new CountingStubHandler((_, uri) => (HttpStatusCode.OK,
            uri.AbsoluteUri.Contains("esearch") ? ESearchHitJson : ESummaryHitJson));
        var handler = new NcbiHttpHandler("", stub) { InitialDelay = TimeSpan.FromMilliseconds(1) };
        var svc = new NcbiService(new HttpClient(handler));

        await svc.SearchAsync(new SeqSearchRequest { Query = "tp53", Database = "ncbi", MaxResults = 1 });

        Assert.All(stub.Requests, uri =>
            Assert.DoesNotContain("api_key", uri.Query));
    }

    // --- task 2: species-mismatch detection (the "wheat cDNA masquerading as human mRNA" trap) ---

    [Fact]
    public async Task SearchAsync_Flags_Species_Mismatch_When_Organism_Filter_Leaked()
    {
        // The user asked for Homo sapiens, but NCBI's loose [Organism] filter let a wheat cDNA
        // through (this is the real trap we hit during the coding-potential experiment). The
        // service must NOT silently return it — it must attach a warning naming the off-species.
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("esearch"))
                return (HttpStatusCode.OK, """{"esearchresult":{"count":"1","idlist":["1"]}}""");
            // esummary returns a Triticum aestivum record (the wrong species)
            return (HttpStatusCode.OK,
                """{"result":{"uids":["1"],"1":{"accessionversion":"BJ250683.1","title":"Triticum aestivum cDNA","slen":472,"moltype":"mRNA","organism":"Triticum aestivum"}}}""");
        }));
        var svc = new NcbiService(http);

        var result = await svc.SearchAsync(new SeqSearchRequest
        {
            Query = "biomol_mRNA", Database = "ncbi", MaxResults = 1, Organism = "Homo sapiens",
        });

        Assert.NotEmpty(result.Warnings);
        Assert.Contains(result.Warnings, w => w.Contains("Triticum aestivum", StringComparison.OrdinalIgnoreCase));
        // The record is NOT dropped — the warning is soft; the user decides.
        Assert.Single(result.Records);
    }

    [Fact]
    public async Task SearchAsync_No_Warning_When_Species_Matches()
    {
        // Happy path: requested Homo sapiens, returned Homo sapiens — no warning.
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("esearch"))
                return (HttpStatusCode.OK, """{"esearchresult":{"count":"1","idlist":["1"]}}""");
            return (HttpStatusCode.OK,
                """{"result":{"uids":["1"],"1":{"accessionversion":"NM_000546.6","title":"TP53","slen":2512,"moltype":"mRNA","organism":"Homo sapiens"}}}""");
        }));
        var svc = new NcbiService(http);

        var result = await svc.SearchAsync(new SeqSearchRequest
        {
            Query = "tp53", Database = "ncbi", MaxResults = 1, Organism = "Homo sapiens",
        });

        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task SearchAsync_No_Warning_When_No_Organism_Requested()
    {
        // No organism filter → no constraint to violate → no warning, regardless of what came back.
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("esearch"))
                return (HttpStatusCode.OK, """{"esearchresult":{"count":"1","idlist":["1"]}}""");
            return (HttpStatusCode.OK,
                """{"result":{"uids":["1"],"1":{"accessionversion":"X","title":"x","slen":8,"moltype":"mRNA","organism":"Arabidopsis thaliana"}}}""");
        }));
        var svc = new NcbiService(http);

        var result = await svc.SearchAsync(new SeqSearchRequest
        {
            Query = "x", Database = "ncbi", MaxResults = 1, // Organism omitted
        });

        Assert.Empty(result.Warnings);
    }

    // --- task 3: accession prefix vs description identity verification ---

    [Fact]
    public async Task FetchSequence_Flags_Accession_Prefix_Mismatch()
    {
        // The user asked for NR_003285 (a non-coding RNA prefix), but the description says
        // "protein" — a classic wrong-version / wrong-accession trap. A soft warning must fire
        // without dropping the record (the sequence may still be useful for inspection).
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("efetch.fcgi"))
                return (HttpStatusCode.OK, ">NR_003285.1\nACGTACGT\n");
            return (HttpStatusCode.OK,
                """{"result":{"uids":["1"],"1":{"accessionversion":"NR_003285.1","title":"some random protein","slen":8,"moltype":"DNA"}}}""");
        }));
        var svc = new NcbiService(http);

        var rec = await svc.FetchSequenceAsync("NR_003285.1");

        Assert.NotNull(rec);
        Assert.NotEmpty(rec!.Warnings);
        Assert.Contains(rec.Warnings, w => w.Contains("NR_003285", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FetchSequence_No_Warning_When_Prefix_Matches_Description()
    {
        // NR_ accession with a non-coding RNA description → no warning. Happy path.
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("efetch.fcgi"))
                return (HttpStatusCode.OK, ">NR_003286.4\nACGTACGT\n");
            return (HttpStatusCode.OK,
                """{"result":{"uids":["1"],"1":{"accessionversion":"NR_003286.4","title":"18S ribosomal RNA","slen":8,"moltype":"DNA"}}}""");
        }));
        var svc = new NcbiService(http);

        var rec = await svc.FetchSequenceAsync("NR_003286.4");

        Assert.NotNull(rec);
        Assert.Empty(rec!.Warnings);
    }

    [Fact]
    public async Task FetchSequence_No_Warning_For_NonRefSeq_Accession()
    {
        // GenBank accessions (e.g. L19088) carry no type prefix — nothing to cross-check, so no
        // warning regardless of the description text.
        var http = new HttpClient(new StubHandler(uri =>
        {
            if (uri.AbsoluteUri.Contains("efetch.fcgi"))
                return (HttpStatusCode.OK, ">L19088.1\nACGTACGT\n");
            return (HttpStatusCode.OK,
                """{"result":{"uids":["1"],"1":{"accessionversion":"L19088.1","title":"anything at all","slen":8,"moltype":"DNA"}}}""");
        }));
        var svc = new NcbiService(http);

        var rec = await svc.FetchSequenceAsync("L19088.1");

        Assert.NotNull(rec);
        Assert.Empty(rec!.Warnings);
    }

    [Fact]
    public async Task FetchGenBankText_Builds_Gb_Rettype_Url()
    {
        // fetch-seq --format genbank (BK-8): the flatfile fetch must request rettype=gb with
        // retmode=text, and return the raw body verbatim (no FASTA line-stitching).
        Uri? seen = null;
        var http = new HttpClient(new StubHandler(uri =>
        {
            seen = uri;
            return (HttpStatusCode.OK, "LOCUS       MGBC000147\nFEATURES\n");
        }));
        var svc = new NcbiService(http);

        var text = await svc.FetchGenBankTextAsync("MGBC000147");

        Assert.NotNull(seen);
        Assert.Contains("efetch.fcgi", seen!.AbsoluteUri);
        Assert.Contains("rettype=gb", seen.AbsoluteUri);
        Assert.Contains("retmode=text", seen.AbsoluteUri);
        Assert.Contains("id=MGBC000147", seen.AbsoluteUri);
        Assert.StartsWith("LOCUS", text);
    }

    [Fact]
    public async Task FetchGenBankText_Region_Maps_To_SeqStartStop()
    {
        // The --region flag must reach the gb fetch the same way it reaches FASTA fetches —
        // efetch's native seq_start/seq_stop (1-based inclusive).
        Uri? seen = null;
        var http = new HttpClient(new StubHandler(uri =>
        {
            seen = uri;
            return (HttpStatusCode.OK, "LOCUS\n");
        }));
        var svc = new NcbiService(http);

        await svc.FetchGenBankTextAsync("MGBC000147", new FetchOptions { Start = 101, Stop = 500 });

        Assert.NotNull(seen);
        Assert.Contains("seq_start=101", seen!.AbsoluteUri);
        Assert.Contains("seq_stop=500", seen.AbsoluteUri);
    }

    [Fact]
    public async Task FetchGenBankText_No_Region_Omits_StartStop()
    {
        Uri? seen = null;
        var http = new HttpClient(new StubHandler(uri =>
        {
            seen = uri;
            return (HttpStatusCode.OK, "LOCUS\n");
        }));
        var svc = new NcbiService(http);

        await svc.FetchGenBankTextAsync("MGBC000147");

        Assert.NotNull(seen);
        Assert.DoesNotContain("seq_start", seen!.AbsoluteUri);
        Assert.DoesNotContain("seq_stop", seen!.AbsoluteUri);
    }
}

public class CBioPortalServiceTests
{
    private static HttpClient MakeClient(string mutationsBody) => new(new StubHandler(uri =>
    {
        var u = uri.AbsoluteUri;
        if (u.Contains("/mutations")) return (HttpStatusCode.OK, mutationsBody);
        if (u.Contains("/studies/")) return (HttpStatusCode.OK,
            """[{"molecularProfileId":"brca_tcga_mutations","molecularAlterationType":"MUTATION_EXTENDED"}]""");
        if (u.Contains("/genes/")) return (HttpStatusCode.OK,
            """{"entrezGeneId":3815,"hugoGeneSymbol":"KRAS"}""");
        return (HttpStatusCode.OK, "[]");
    }));

    [Fact]
    public async Task Search_UsesChromosomeFromApi_NotHardcodedChr17()
    {
        // KRAS is on chr12; the accession must reflect the API's chr field, not a hardcoded chr17.
        var body = """[{"chr":"12","startPosition":25,"referenceAllele":"G","variantAllele":"T","proteinChange":"G12V","mutationType":"Missense_Mutation","gene":{"hugoGeneSymbol":"KRAS"}}]""";
        var svc = new CBioPortalService(MakeClient(body));
        var res = await svc.SearchAsync(new SeqSearchRequest { Query = "KRAS", Database = "cbioportal", Organism = "brca" });

        Assert.NotEmpty(res.Records);
        Assert.Contains("chr12", res.Records[0].Accession);
        Assert.DoesNotContain("chr17", res.Records[0].Accession);
    }

    [Fact]
    public async Task Search_TotalCount_ReflectsAllGroups_NotTruncated()
    {
        int n = 30;
        var muts = Enumerable.Range(0, n)
            .Select(i => "{\"chr\":\"17\",\"startPosition\":" + (100 + i)
                + ",\"referenceAllele\":\"A\",\"variantAllele\":\"T\",\"proteinChange\":\"P" + i
                + "L\",\"mutationType\":\"Missense_Mutation\",\"gene\":{\"hugoGeneSymbol\":\"TP53\"}}")
            .ToArray();
        var body = "[" + string.Join(",", muts) + "]";

        var svc = new CBioPortalService(MakeClient(body));
        var res = await svc.SearchAsync(new SeqSearchRequest
        { Query = "TP53", Database = "cbioportal", Organism = "brca", MaxResults = 5 });

        Assert.True(res.TotalCount > res.Records.Count,
            $"TotalCount ({res.TotalCount}) should exceed the returned page ({res.Records.Count})");
        Assert.Equal(n, res.TotalCount);
        Assert.Equal(5, res.Records.Count);
    }
}

public class EnsemblServiceTests
{
    private static HttpClient MakeClient(string body) =>
        new(new StubHandler(_ => (HttpStatusCode.OK, body)));

    [Fact]
    public async Task FetchSequence_NumericVersion_AppendedToAccession()
    {
        var svc = new EnsemblService(MakeClient("""{"id":"ENSG1","seq":"ACGT","version":4}"""));
        var rec = await svc.FetchSequenceAsync("ENSG1");
        Assert.NotNull(rec);
        Assert.Equal("ENSG1.4", rec!.Accession);
    }

    [Fact]
    public async Task FetchSequence_StringVersion_DoesNotThrow_AndFallsBack()
    {
        // version as a string used to throw via GetInt32(); now it is ignored (falls back to null).
        var svc = new EnsemblService(MakeClient("""{"id":"ENSG1","seq":"ACGT","version":"4"}"""));
        var rec = await svc.FetchSequenceAsync("ENSG1");
        Assert.NotNull(rec);
        Assert.Equal("ENSG1", rec!.Accession);   // no ".version" suffix
    }

    [Fact]
    public async Task Ensembl_Search_SymbolLookup_ReturnsSingleRecord()
    {
        // SearchAsync maps (species, symbol) → GET /lookup/symbol/:species/:symbol.
        // A hit is a single Ensembl gene record (the old /api/search free-text endpoint 404s —
        // it never existed on rest.ensembl.org).
        var http = new HttpClient(new StubHandler(url =>
        {
            var body = url.ToString().Contains("/lookup/symbol/homo_sapiens/BRCA1")
                ? """{"id":"ENSG00000012048","display_name":"BRCA1","description":"BRCA1 DNA repair associated","length":7098}"""
                : """{"error":"not found"}""";
            return (HttpStatusCode.OK, body);
        }));
        var svc = new EnsemblService(http);
        var res = await svc.SearchAsync(new SeqSearchRequest
        {
            Query = "BRCA1", Database = "ensembl", Organism = "Homo sapiens",
        });
        Assert.Equal(1, res.TotalCount);
        Assert.Single(res.Records);
        Assert.Equal("ENSG00000012048", res.Records[0].Accession);
    }

    [Fact]
    public async Task Ensembl_Search_InlineBinomial_ExtractsSpecies()
    {
        // A Latin binomial in the query doubles as the species; the rest is the symbol.
        Uri? requestedUrl = null;
        var http = new HttpClient(new StubHandler(req =>
        {
            requestedUrl = req;
            return (HttpStatusCode.OK, """{"id":"ENSFCAG00000021961","display_name":"TFRC","length":6974}""");
        }));
        var svc = new EnsemblService(http);
        var res = await svc.SearchAsync(new SeqSearchRequest { Query = "Felis catus TFRC", Database = "ensembl" });
        Assert.NotNull(requestedUrl);
        Assert.Contains("/lookup/symbol/felis_catus/TFRC", requestedUrl!.ToString());
        Assert.Equal(1, res.TotalCount);
        Assert.Equal("Felis catus", res.Records[0].Organism);
    }

    [Fact]
    public async Task Ensembl_Search_NoSpecies_ThrowsActionableError()
    {
        // Without a species (no --organism, no inline binomial) the lookup cannot run — the
        // error must tell the user what to do, not surface a 404 stack trace.
        var svc = new EnsemblService(MakeClient("{}"));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.SearchAsync(new SeqSearchRequest { Query = "BRCA1", Database = "ensembl" }));
        Assert.Contains("--organism", ex.Message);
    }

    [Fact]
    public async Task Ensembl_Search_UnknownSymbol_ReturnsEmptyResult()
    {
        // A 404 from the lookup endpoint is a normal empty result, not an exception.
        var http = new HttpClient(new StubHandler(_ => (HttpStatusCode.NotFound, """{"error":"not found"}""")));
        var svc = new EnsemblService(http);
        var res = await svc.SearchAsync(new SeqSearchRequest
        {
            Query = "NOSUCHGENE", Database = "ensembl", Organism = "Homo sapiens",
        });
        Assert.Equal(0, res.TotalCount);
        Assert.Empty(res.Records);
    }

    [Fact]
    public async Task Ensembl_Search_MultiWordWithoutBinomial_ThrowsActionableError()
    {
        // Free text ("genome assembly") is not a symbol — error must say what Ensembl CAN do.
        var svc = new EnsemblService(MakeClient("{}"));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.SearchAsync(new SeqSearchRequest
            {
                Query = "whole genome", Database = "ensembl", Organism = "Homo sapiens",
            }));
        Assert.Contains("gene symbol", ex.Message);
    }
}
