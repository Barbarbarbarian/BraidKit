using System.Net;
using BraidKit.Core.Analysis;
using BraidKit.Core.DataSource;

namespace BraidKit.Tests.DataSource;

/// <summary>
/// Mock-HTTP tests for <see cref="UniProtService.FetchAnnotationsAsync"/> and its rendering.
/// Following the ClinVar precedent: the value is almost entirely in JSON parsing (feature
/// type / description / 1-based location coordinates), so a parse regression needs a mock to
/// be caught. Sample JSON mirrors the real P00766 (chymotrypsinogen A) feature table,
/// including the classic His57/Asp102/Ser195 charge-relay active sites.
/// </summary>
public class UniProtServiceTests
{
    private const string EntryJson = """
    {
        "primaryAccession": "P00766",
        "proteinDescription": {
            "recommendedName": { "fullName": { "value": "Chymotrypsinogen A" } }
        },
        "organism": { "scientificName": "Bos taurus" },
        "sequence": { "length": 245, "value": "MILSAALDENLQK" },
        "features": [
            {
                "type": "Signal",
                "location": { "start": { "value": 1 }, "end": { "value": 15 } }
            },
            {
                "type": "Chain",
                "description": "Chymotrypsin A chain B",
                "location": { "start": { "value": 16 }, "end": { "value": 146 } }
            },
            {
                "type": "Domain",
                "description": "Peptidase S1",
                "location": { "start": { "value": 16 }, "end": { "value": 243 } }
            },
            {
                "type": "Active site",
                "description": "Charge relay system",
                "location": { "start": { "value": 57 }, "end": { "value": 57 } }
            },
            {
                "type": "Active site",
                "description": "Charge relay system",
                "location": { "start": { "value": 102 }, "end": { "value": 102 } }
            },
            {
                "type": "Disulfide bond",
                "location": { "start": { "value": 42 }, "end": { "value": 58 } }
            },
            {
                "type": "Region",
                "location": { "start": { "value": null }, "end": { "value": 5 } }
            }
        ]
    }
    """;

    [Fact]
    public async Task FetchAnnotations_ParsesFeatures_And_Skips_Malformed()
    {
        using var http = new HttpClient(new SingleResponseHandler(EntryJson));
        var service = new UniProtService(http);

        var annot = await service.FetchAnnotationsAsync("P00766");

        Assert.Equal("P00766", annot.Record.Accession);
        Assert.Equal("Chymotrypsinogen A", annot.Record.Name);
        Assert.Equal(6, annot.Features.Count); // the null-coordinate Region is skipped

        var domain = annot.Features.Single(f => f.Type == "Domain");
        Assert.Equal("Peptidase S1", domain.Description);
        Assert.Equal(16, domain.Start);
        Assert.Equal(243, domain.End);

        var sites = annot.Features.Where(f => f.Type == "Active site").ToList();
        Assert.Equal(new[] { 57, 102 }, sites.Select(f => f.Start));
        Assert.All(sites, f => Assert.Equal(f.Start, f.End)); // single-position sites
    }

    [Fact]
    public void Analyze_GroupsFeatures_WithSortedCoordinates()
    {
        using var http = new HttpClient(new SingleResponseHandler(EntryJson));
        var service = new UniProtService(http);
        var annot = service.FetchAnnotationsAsync("P00766").GetAwaiter().GetResult();

        var output = AnnotAnalyzer.Analyze(annot.Record, annot.Features);
        var flat = System.Text.RegularExpressions.Regex.Replace(output, @"\s+", " ");

        Assert.Contains("P00766 Chymotrypsinogen A [Bos taurus] (245 aa) — UniProt annotations", flat);
        Assert.Contains("Domains & repeats Domain 16 - 243 Peptidase S1", flat);
        Assert.Contains("Maturation (chains & peptides) Signal 1 - 15 Chain 16 - 146 Chymotrypsin A chain B", flat);
        Assert.Contains("Active & binding sites Active site 57 Charge relay system", flat);
        Assert.Contains("Disulfide bonds Disulfide bond 42 - 58", flat);
        // Signal (1-15) sorts before Chain (16-146) inside the maturation group.
        Assert.True(output.IndexOf("Signal", StringComparison.Ordinal) < output.IndexOf("Chymotrypsin A chain B", StringComparison.Ordinal));
    }

    private sealed class SingleResponseHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json),
            });
    }
}
