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
    public async Task Ensembl_Search_PossibleTotal_OverridesPageCount()
    {
        // "possible_total" carries the true hit count; without it TotalCount fell back to page size.
        var http = new HttpClient(new StubHandler(_ => (HttpStatusCode.OK,
            """{"hits":[{"id":"ENSG1","name":"n"}],"possible_total":1234}""")));
        var svc = new EnsemblService(http);
        var res = await svc.SearchAsync(new SeqSearchRequest { Query = "BRCA1", Database = "ensembl" });
        Assert.Equal(1234, res.TotalCount);
        Assert.Single(res.Records);
    }
}
