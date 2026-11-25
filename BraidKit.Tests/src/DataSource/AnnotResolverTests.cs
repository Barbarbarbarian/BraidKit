using System.Net;
using BraidKit.Core.DataSource;

namespace BraidKit.Tests.DataSource;

/// <summary>
/// Tests for the GenBank→UniProt annotation resolver. All network calls are stubbed —
/// the GenBank flatfile is a realistic viral CDS record (gene, organism, GeneID xref).
/// </summary>
public class AnnotResolverTests
{
    private const string GenBankText = """
    LOCUS       LC948067                 5153 bp    DNA     linear   VRL 12-MAR-2020
    DEFINITION  Feline panleukopenia virus isolate 714 VP2 gene, complete cds.
    ACCESSION   LC948067
    VERSION     LC948067.1
    SOURCE      Feline panleukopenia virus
      ORGANISM  Feline panleukopenia virus
                Viruses; ssDNA viruses; Parvoviridae; Parvovirinae; Protoparvovirus.
    FEATURES             Location/Qualifiers
         source          1..5153
                         /organism="Feline panleukopenia virus"
                         /db_xref="taxon:10786"
         CDS             <1..>5153
                         /gene="VP2"
                         /codon_start=1
                         /product="capsid protein VP2"
                         /db_xref="GeneID:24713432"
    ORIGIN
        1 ggtctgagct gtcaagcaca
    //
    """;

    private static HttpClient StubNcbi(string body) =>
        new(new DelegateHandler(_ => (HttpStatusCode.OK, body)));

    private static HttpClient StubUniProt(Func<Uri, (HttpStatusCode, string)> respond) =>
        new(new DelegateHandler(respond));

    private sealed class DelegateHandler(Func<Uri, (HttpStatusCode, string)> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (code, body) = respond(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Resolve_ExtractsOrganism_Gene_And_GeneIds()
    {
        // The resolver must pull ORGANISM (used by the caller for the namesake warning),
        // the gene symbol (fallback search), and the GeneID xref (primary search).
        var queries = new List<string>();
        var ncbi = new NcbiService(StubNcbi(GenBankText));
        var uniprot = new UniProtService(StubUniProt(req =>
        {
            queries.Add(Uri.UnescapeDataString(req.Query));
            return (HttpStatusCode.OK, """{"results":[]}""");
        }));

        var result = await AnnotResolver.ResolveAsync(ncbi, uniprot, "LC948067.1");

        Assert.Equal("Feline panleukopenia virus", result.SourceOrganism);
        // The xref query runs first (primary path); a fallback follows when it returns nothing.
        Assert.Contains(queries, q => q.Contains("xref:GeneID-24713432"));
        Assert.Contains(queries, q => q.Contains("gene:VP2"));
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task Resolve_FallsBackToGeneSearch_WhenXrefEmpty()
    {
        string? fallbackQuery = null;
        var ncbi = new NcbiService(StubNcbi(GenBankText));
        var uniprot = new UniProtService(StubUniProt(req =>
        {
            if (Uri.UnescapeDataString(req.Query).Contains("xref:")) return (HttpStatusCode.OK, """{"results":[]}""");
            fallbackQuery = req.Query;
            return (HttpStatusCode.OK, """{"results":[{"primaryAccession":"P04864","proteinDescription":{"recommendedName":{"fullName":{"value":"Capsid protein VP1"}}},"organism":{"scientificName":"Feline panleukopenia virus"}}]}""");
        }));

        var result = await AnnotResolver.ResolveAsync(ncbi, uniprot, "LC948067.1");

        Assert.NotNull(fallbackQuery);
        Assert.Contains("gene:VP2", Uri.UnescapeDataString(fallbackQuery!));
        Assert.Contains("Feline panleukopenia virus", Uri.UnescapeDataString(fallbackQuery!));
        Assert.Single(result.Candidates);
        Assert.Equal("P04864", result.Candidates[0].Accession);
    }

    private const string ConMasterText = """
    LOCUS       NC_001136            1531933 bp    DNA     linear   CON 10-JUL-2026
    DEFINITION  Saccharomyces cerevisiae S288C chromosome IV, complete sequence.
    ACCESSION   NC_001136
    FEATURES             Location/Qualifiers
         source          1..1531933
                         /organism="Saccharomyces cerevisiae S288C"
    CONTIG      join(NC_002751.1..NC_002751.2)
    //
    """;

    [Fact]
    public async Task Resolve_ConMaster_AddsGuidanceNote()
    {
        // CON 主记录（RefSeq 染色体）的 master FEATURES 没有 CDS——必须提示 Agent
        // 去组件 accession 上找注释，而不是静默返回空结果（BK-3）。
        var ncbi = new NcbiService(StubNcbi(ConMasterText));
        var uniprot = new UniProtService(StubUniProt(_ => (HttpStatusCode.OK, """{"results":[]}""")));

        var result = await AnnotResolver.ResolveAsync(ncbi, uniprot, "NC_001136");

        Assert.Contains(result.Notes, n => n.Contains("CON master record"));
    }

    [Fact]
    public async Task Resolve_CrlfLineEndings_StillParsesOrganism()
    {
        // NCBI efetch returns CRLF line endings; $ in .NET multiline regex matches before \n
        // but (.+) swallows the \r — the value must end up trimmed regardless.
        var crlfText = GenBankText.Replace("\n", "\r\n");
        var ncbi = new NcbiService(StubNcbi(crlfText));
        var uniprot = new UniProtService(StubUniProt(_ => (HttpStatusCode.OK, """{"results":[]}""")));

        var result = await AnnotResolver.ResolveAsync(ncbi, uniprot, "LC948067.1");

        Assert.Equal("Feline panleukopenia virus", result.SourceOrganism);
    }
}
