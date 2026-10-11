using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace BraidKit.Core.DataSource;

internal sealed class MolecularProfile
{
    [JsonPropertyName("molecularProfileId")]
    public string MolecularProfileId { get; set; } = "";

    [JsonPropertyName("molecularAlterationType")]
    public string MolecularAlterationType { get; set; } = "";
}

internal sealed class MutationRecord
{
    [JsonPropertyName("startPosition")]
    public long StartPosition { get; set; }

    [JsonPropertyName("chr")]
    public string? Chr { get; set; }

    [JsonPropertyName("referenceAllele")]
    public string ReferenceAllele { get; set; } = "";

    [JsonPropertyName("variantAllele")]
    public string VariantAllele { get; set; } = "";

    [JsonPropertyName("proteinChange")]
    public string? ProteinChange { get; set; }

    [JsonPropertyName("mutationType")]
    public string? MutationType { get; set; }

    [JsonPropertyName("gene")]
    public GeneInfo? Gene { get; set; }
}

internal sealed class GeneInfo
{
    [JsonPropertyName("hugoGeneSymbol")]
    public string HugoGeneSymbol { get; set; } = "";
}

internal sealed class GeneLookup
{
    [JsonPropertyName("entrezGeneId")]
    public int EntrezGeneId { get; set; }

    [JsonPropertyName("hugoGeneSymbol")]
    public string HugoGeneSymbol { get; set; } = "";
}

[JsonSerializable(typeof(List<MolecularProfile>))]
[JsonSerializable(typeof(List<MutationRecord>))]
[JsonSerializable(typeof(GeneLookup))]
internal partial class CBioPortalJsonContext : JsonSerializerContext { }

public sealed class CBioPortalService : ISequenceService
{
    private readonly HttpClient _http;
    public string DatabaseName => "cbioportal";

    private const string BaseUrl = "https://www.cbioportal.org/api";

    // Known TCGA studies, mapping from short code to full name
    private static readonly Dictionary<string, string> Studies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["brca"] = "Breast Invasive Carcinoma",
        ["luad"] = "Lung Adenocarcinoma",
        ["lusc"] = "Lung Squamous Cell Carcinoma",
        ["acc"] = "Adrenocortical Carcinoma",
        ["blca"] = "Bladder Urothelial Carcinoma",
        ["cesc"] = "Cervical Squamous Cell Carcinoma",
        ["chol"] = "Cholangiocarcinoma",
        ["coad"] = "Colon Adenocarcinoma",
        ["dlbc"] = "Diffuse Large B-Cell Lymphoma",
        ["esca"] = "Esophageal Carcinoma",
        ["gbm"] = "Glioblastoma Multiforme",
        ["hnsc"] = "Head and Neck Squamous Cell Carcinoma",
        ["kich"] = "Kidney Chromophobe",
        ["kirc"] = "Kidney Renal Clear Cell Carcinoma",
        ["kirp"] = "Kidney Renal Papillary Cell Carcinoma",
        ["lgg"] = "Lower Grade Glioma",
        ["lihc"] = "Liver Hepatocellular Carcinoma",
        ["meso"] = "Mesothelioma",
        ["ov"] = "Ovarian Serous Cystadenocarcinoma",
        ["paad"] = "Pancreatic Adenocarcinoma",
        ["pcpg"] = "Pheochromocytoma and Paraganglioma",
        ["prad"] = "Prostate Adenocarcinoma",
        ["read"] = "Rectum Adenocarcinoma",
        ["sarc"] = "Sarcoma",
        ["skcm"] = "Skin Cutaneous Melanoma",
        ["stad"] = "Stomach Adenocarcinoma",
        ["tgct"] = "Testicular Germ Cell Tumors",
        ["thca"] = "Thyroid Carcinoma",
        ["thym"] = "Thymoma",
        ["ucec"] = "Uterine Corpus Endometrial Carcinoma",
        ["ucs"] = "Uterine Carcinosarcoma",
        ["uvm"] = "Uveal Melanoma",
    };

    public CBioPortalService(HttpClient http)
    {
        _http = http;
        // Do NOT mutate the injected client's Timeout — it may be shared (e.g. the MCP host's
        // singleton, which all four services use). A per-search timeout is applied via
        // CancellationToken in SearchAsync instead.
    }

    public async Task<SeqSearchResult> SearchAsync(SeqSearchRequest request)
    {
        var gene = request.Query.ToUpperInvariant();
        var studyCode = request.Organism ?? "brca";
        var studyId = $"{studyCode}_tcga";

        var results = new List<SeqRecord>();

        try
        {
            // Per-search timeout (do not mutate the shared HttpClient's Timeout).
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            // Step 1: look up entrezGeneId for the gene
            var geneUrl = $"{BaseUrl}/genes/{Uri.EscapeDataString(gene)}";
            var geneLookup = await _http.GetFromJsonAsync(geneUrl, CBioPortalJsonContext.Default.GeneLookup, timeout.Token);
            if (geneLookup is null)
                return new SeqSearchResult { Records = [], TotalCount = 0, Query = request.Query, Database = DatabaseName };

            var entrezId = geneLookup.EntrezGeneId;

            // Step 2: find mutation profile
            var profilesUrl = $"{BaseUrl}/studies/{studyId}/molecular-profiles";
            var profiles = await _http.GetFromJsonAsync(profilesUrl, CBioPortalJsonContext.Default.ListMolecularProfile, timeout.Token);
            if (profiles is null)
                return new SeqSearchResult { Records = results, TotalCount = 0, Query = request.Query, Database = DatabaseName };

            var mutProfile = profiles.Find(p => p.MolecularAlterationType == "MUTATION_EXTENDED");
            if (mutProfile is null)
            {
                results.Add(new SeqRecord
                {
                    Accession = "no_profile",
                    Name = $"No mutation profile for study {studyId}",
                    Database = DatabaseName,
                    Length = 0,
                });
                return new SeqSearchResult { Records = results, TotalCount = 0, Query = request.Query, Database = DatabaseName };
            }

            // Step 3: get mutations for this gene
            var sampleListId = $"{studyId}_all";
            var mutUrl = $"{BaseUrl}/molecular-profiles/{mutProfile.MolecularProfileId}/mutations" +
                         $"?entrezGeneId={entrezId}&sampleListId={sampleListId}" +
                         $"&projection=SUMMARY";
            var mutations = await _http.GetFromJsonAsync(mutUrl, CBioPortalJsonContext.Default.ListMutationRecord, timeout.Token);

            if (mutations is null || mutations.Count == 0)
            {
                results.Add(new SeqRecord
                {
                    Accession = "no_mutations",
                    Name = $"No {gene} mutations in {studyId}",
                    Description = $"Try: --organism luad, prad, coad (different cancer types)",
                    Database = DatabaseName,
                    Length = 0,
                });
                return new SeqSearchResult { Records = results, TotalCount = 0, Query = request.Query, Database = DatabaseName };
            }

            var studyName = Studies.GetValueOrDefault(studyCode, studyId);
            var allGroups = mutations
                .GroupBy(m => $"{m.ReferenceAllele}>{m.VariantAllele} at {m.StartPosition}")
                .ToList();
            var totalGroups = allGroups.Count;
            var grouped = allGroups.Take(request.MaxResults).ToList();

            foreach (var group in grouped)
            {
                var m = group.First();
                var aaChange = m.ProteinChange ?? "?";
                var mutType = m.MutationType ?? "?";
                var count = group.Count();
                var chr = string.IsNullOrEmpty(m.Chr) ? "?"
                        : m.Chr.StartsWith("chr", StringComparison.OrdinalIgnoreCase) ? m.Chr
                        : "chr" + m.Chr;
                var acc = $"{chr}:{m.StartPosition}:{m.ReferenceAllele}>{m.VariantAllele}";
                var desc = $"{gene} {aaChange} ({mutType}) in {studyName} — {count} samples";

                results.Add(new SeqRecord
                {
                    Accession = acc,
                    Name = $"{gene} {aaChange}",
                    Description = desc,
                    Organism = "Homo sapiens",
                    Length = 1,
                    SequenceType = "somatic mutation",
                    Database = DatabaseName,
                    Url = $"https://www.cbioportal.org/patient?studyId={studyId}&gene={gene}",
                });
            }

            return new SeqSearchResult { Records = results, TotalCount = totalGroups, Query = request.Query, Database = DatabaseName };
        }
        catch (HttpRequestException ex)
        {
            results.Add(new SeqRecord
            {
                Accession = "error",
                Name = $"API error: {ex.Message}",
                Description = $"Study '{studyId}' not found. Try: --organism brca, luad, prad, coad, skcm",
                Database = DatabaseName,
                Length = 0,
            });
            return new SeqSearchResult { Records = results, TotalCount = 0, Query = request.Query, Database = DatabaseName };
        }
    }

    public Task<SeqRecord?> FetchSequenceAsync(string id, FetchOptions? options = null)
    {
        // Not implemented for cBioPortal — mutations don't have stable single accessions
        return Task.FromResult<SeqRecord?>(null);
    }
}
