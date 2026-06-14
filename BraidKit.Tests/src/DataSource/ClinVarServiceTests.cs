using System.Net;
using BraidKit.Core.DataSource;

namespace BraidKit.Tests.DataSource;

/// <summary>
/// Integration tests for <see cref="ClinVarService"/> using an <see cref="HttpMessageHandler"/> mock.
/// This is BraidKit's first mock-HTTP test — ClinVar's value is ~entirely in JSON parsing
/// (germline_classification.trait_set[].trait_name and friends), so pure-structure tests would not
/// catch a parse regression. The sample responses are real ClinVar esearch/esummary JSON for the
/// TP53 R175H hotspot (the canonical cancer variant example).
/// </summary>
public class ClinVarServiceTests
{
    private const string SearchJson = """
    {
        "esearchresult": {
            "count": "2",
            "idlist": ["1277778", "1277779"]
        }
    }
    """;

    private const string SummaryJson = """
    {
        "result": {
            "uids": ["1277778", "1277779"],
            "1277778": {
                "uid": "1277778",
                "title": "NM_000546.6(TP53):c.524G>A (p.Arg175His)",
                "obj_type": "single nucleotide variant",
                "variation_set": [
                    {
                        "variation_name": "NM_000546.6(TP53):c.524G>A (p.Arg175His)",
                        "cdna_change": "c.524G>A",
                        "variation_loc": [
                            {
                                "assembly_name": "GRCh38",
                                "chr": "17",
                                "display_start": "7675088",
                                "display_stop": "7675088",
                                "start": "7675088",
                                "stop": "7675088"
                            }
                        ]
                    }
                ],
                "germline_classification": {
                    "description": "Pathogenic",
                    "review_status": "reviewed by expert panel",
                    "last_evaluated": "2024/09/06 00:00",
                    "trait_set": [
                        { "trait_name": "Li-Fraumeni syndrome" },
                        { "trait_name": "Breast cancer" }
                    ]
                },
                "genes": [
                    { "symbol": "TP53", "geneid": "7157" }
                ],
                "protein_change": "R175H",
                "accession": "VCV000012374"
            },
            "1277779": {
                "uid": "1277779",
                "title": "NM_000546.6(TP53):c.817C>T (p.Arg273Cys)",
                "variation_set": [
                    {
                        "variation_name": "NM_000546.6(TP53):c.817C>T (p.Arg273Cys)",
                        "cdna_change": "c.817C>T"
                    }
                ],
                "germline_classification": {
                    "description": "Likely Pathogenic",
                    "review_status": "criteria provided, single submitter",
                    "trait_set": [
                        { "trait_name": "Li-Fraumeni syndrome" }
                    ]
                },
                "genes": [
                    { "symbol": "TP53" }
                ],
                "protein_change": "R273C",
                "accession": "VCV000012375"
            }
        }
    }
    """;

    private const string EmptySearchJson = """
    {
        "esearchresult": {
            "count": "0",
            "idlist": []
        }
    }
    """;

    [Fact]
    public async Task SearchAsync_ParsesAllVariantDimensions()
    {
        using var handler = new MockHttpHandler(SearchJson, SummaryJson);
        using var http = new HttpClient(handler);
        var service = new ClinVarService(http);

        var result = await service.SearchAsync(new() { Query = "TP53 R175H", MaxResults = 10 });

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(2, result.Records.Count);

        var first = result.Records[0];
        Assert.Equal("1277778", first.VariationId);
        Assert.Equal("NM_000546.6(TP53):c.524G>A (p.Arg175His)", first.Title);
        Assert.Equal("TP53", first.GeneSymbol);
        Assert.Equal("R175H", first.ProteinChange);
        Assert.Equal("c.524G>A", first.CdnaChange);
        Assert.Equal("Pathogenic", first.ClinicalSignificance);
        Assert.Equal("reviewed by expert panel", first.ReviewStatus);
        Assert.Equal("2024/09/06 00:00", first.LastEvaluated);
        Assert.Equal(new[] { "Li-Fraumeni syndrome", "Breast cancer" }, first.Conditions);
        Assert.Equal("17", first.Chromosome);
        Assert.Equal(7675088L, first.Start);
        Assert.Equal(7675088L, first.Stop);
        Assert.Equal("GRCh38", first.Assembly);
        Assert.Equal("VCV000012374", first.Accession);
        Assert.Equal("https://www.ncbi.nlm.nih.gov/clinvar/variation/1277778/", first.Url);

        var second = result.Records[1];
        Assert.Equal("Likely Pathogenic", second.ClinicalSignificance);
        Assert.Equal("criteria provided, single submitter", second.ReviewStatus);
        // The second variant has no variation_loc — coordinates must be null, not crash.
        Assert.Null(second.Chromosome);
        Assert.Null(second.Start);
    }

    [Fact]
    public async Task SearchAsync_ReturnsEmpty_WhenNoHits()
    {
        using var handler = new MockHttpHandler(EmptySearchJson, "{}");
        using var http = new HttpClient(handler);
        var service = new ClinVarService(http);

        var result = await service.SearchAsync(new() { Query = "nonexistent" });

        Assert.Equal(0, result.TotalCount);
        Assert.Empty(result.Records);
    }

    [Fact]
    public async Task FetchAsync_ReturnsSingleRecord()
    {
        using var handler = new MockHttpHandler("{}", SummaryJson);
        using var http = new HttpClient(handler);
        var service = new ClinVarService(http);

        var record = await service.FetchAsync("1277778");

        Assert.NotNull(record);
        Assert.Equal("1277778", record!.VariationId);
        Assert.Equal("Pathogenic", record.ClinicalSignificance);
        Assert.Equal("TP53", record.GeneSymbol);
    }

    [Fact]
    public async Task FetchAsync_ReturnsNull_WhenNotFound()
    {
        var emptySummary = """
        { "result": { "uids": [] } }
        """;
        using var handler = new MockHttpHandler("{}", emptySummary);
        using var http = new HttpClient(handler);
        var service = new ClinVarService(http);

        var record = await service.FetchAsync("99999999");

        Assert.Null(record);
    }

    [Fact]
    public async Task FetchAsync_ThrowsClearError_OnRateLimit()
    {
        using var handler = new RateLimitMockHandler();
        using var http = new HttpClient(handler);
        var service = new ClinVarService(http);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.FetchAsync("1277778"));

        Assert.Contains("rate limit", ex.Message.ToLowerInvariant());
    }

    [Fact]
    public void ServiceFactory_CreateClinVarService_ReturnsClinVarService()
    {
        using var http = new HttpClient();
        var svc = ServiceFactory.CreateClinVarService(http);
        Assert.IsType<ClinVarService>(svc);
    }

    // ── test seams ──

    /// <summary>Returns the search JSON for esearch requests, the summary JSON otherwise.</summary>
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly string _searchJson;
        private readonly string _summaryJson;

        public MockHttpHandler(string searchJson, string summaryJson)
        {
            _searchJson = searchJson;
            _summaryJson = summaryJson;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = request.RequestUri?.AbsoluteUri.Contains("esearch") == true
                ? _searchJson
                : _summaryJson;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content),
            });
        }
    }

    private sealed class RateLimitMockHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage((HttpStatusCode)429)
            {
                Content = new StringContent("Too Many Requests"),
            });
    }
}
