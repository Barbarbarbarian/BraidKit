using System.Net;
using System.Text.Json;

namespace BraidKit.Core.DataSource;

/// <summary>
/// ClinVar client over NCBI E-utilities (esearch + esummary, db=clinvar). The transport layer is
/// the same one <see cref="NcbiService"/> already uses; this service specialises the parsing for
/// ClinVar's variant-centric schema (germline/clinical-impact/oncogenicity classification,
/// variation_set coordinates, trait_set conditions). Migrated from GalenQ, where ClinVar was
/// previously force-fit into a literature <c>Article</c> model — here it is modelled on its real
/// dimensions as <see cref="ClinVarRecord"/>.
/// </summary>
public sealed class ClinVarService : IClinVarService
{
    private const string ESearchUrl = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esearch.fcgi";
    private const string ESummaryUrl = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esummary.fcgi";

    private readonly HttpClient _http;

    public string DatabaseName => "clinvar";

    /// <param name="http">Caller owns the lifecycle (CLI: per-call; MCP: shared singleton).</param>
    public ClinVarService(HttpClient http)
    {
        _http = http;
    }

    public async Task<ClinVarSearchResult> SearchAsync(ClinVarRequest request, CancellationToken ct = default)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["db"] = "clinvar",
            ["term"] = request.Query,
            ["retmode"] = "json",
            ["retmax"] = request.MaxResults.ToString(),
            ["retstart"] = request.Offset.ToString(),
        };
        if (request.Sort is not null) queryParams["sort"] = request.Sort;

        var url = UrlBuilder.Build(ESearchUrl, queryParams);
        var json = await _http.GetStringAsync(url, ct).ConfigureAwait(false);

        List<string> ids;
        int totalCount;
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("esearchresult", out var esr) ||
                !esr.TryGetProperty("idlist", out var idList))
            {
                return new ClinVarSearchResult { TotalCount = 0, Records = [], Query = request.Query };
            }

            totalCount = esr.TryGetProperty("count", out var countEl)
                ? (int.TryParse(countEl.GetString(), out var c) ? c : 0)
                : 0;

            ids = new List<string>();
            foreach (var id in idList.EnumerateArray())
                ids.Add(id.GetString() ?? "");
        }

        var records = await FetchRecordsAsync(ids, ct).ConfigureAwait(false);
        return new ClinVarSearchResult
        {
            TotalCount = totalCount,
            Records = records,
            Query = request.Query,
        };
    }

    public async Task<ClinVarRecord?> FetchAsync(string variationId, CancellationToken ct = default)
    {
        var records = await FetchRecordsAsync([variationId], ct).ConfigureAwait(false);
        return records.Count > 0 ? records[0] : null;
    }

    private async Task<IReadOnlyList<ClinVarRecord>> FetchRecordsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];

        var queryParams = new Dictionary<string, string>
        {
            ["db"] = "clinvar",
            ["id"] = string.Join(",", ids),
            ["retmode"] = "json",
        };
        var url = UrlBuilder.Build(ESummaryUrl, queryParams);

        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new HttpRequestException(
                $"Failed to connect to NCBI E-utilities. Please check your network. ({ex.Message})");
        }

        // NCBI rate limit (3 req/s without API key). Surface a clear, actionable error rather
        // than a raw 429. With an API key the limit rises to 10 req/s.
        if ((int)response.StatusCode == 429)
        {
            throw new InvalidOperationException(
                "NCBI API rate limit exceeded (3 req/s without API key). " +
                "Wait a moment and try again, or set an NCBI API key for higher limits (10 req/s). " +
                "See: https://www.ncbi.nlm.nih.gov/books/NBK25497/");
        }

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseRecords(json);
    }

    // ── JSON parsing ──
    //
    // ClinVar esummary JSON shape (abridged):
    //   { "result": { "uids": ["1277778"],
    //     "1277778": { "uid":..., "title":..., "obj_type":...,
    //       "variation_set": [{ "variation_name":..., "cdna_change":...,
    //         "variation_loc": [{ "assembly_name":..., "chr":..., "display_start":...,
    //           "display_stop":..., "start":..., "stop":... }] }],
    //       "germline_classification": { "description":..., "review_status":...,
    //         "last_evaluated":..., "trait_set": [{ "trait_name":... }] },
    //       "clinical_impact_classification": { ... },   // somatic variants
    //       "oncogenicity_classification": { ... },      // cancer variants
    //       "genes": [{ "symbol":... }], "protein_change":..., "accession":... } } }
    //
    // Classification falls back across germline → clinical_impact → oncogenicity: a variant has
    // exactly one of these depending on its kind, so the first non-empty one wins.

    private static IReadOnlyList<ClinVarRecord> ParseRecords(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("result", out var result)) return [];

        var records = new List<ClinVarRecord>();
        foreach (var item in result.EnumerateObject())
        {
            if (item.Name == "uids") continue;
            if (item.Value.ValueKind != JsonValueKind.Object) continue;

            var rec = ParseRecord(item.Value);
            if (rec is not null) records.Add(rec);
        }
        return records;
    }

    private static ClinVarRecord? ParseRecord(JsonElement v)
    {
        var uid = v.GetPropertyOrNull("uid")?.GetString();
        if (uid is null) return null;

        var title = v.GetPropertyOrNull("title")?.GetString();
        var accession = v.GetPropertyOrNull("accession")?.GetString() ?? uid;

        // variation_set[0]: cDNA change + genomic coordinates.
        string? cdnaChange = null;
        string? chromosome = null;
        long? start = null, stop = null;
        string? assembly = null;
        if (v.GetPropertyOrNull("variation_set") is { ValueKind: JsonValueKind.Array } vs
            && vs.GetArrayLength() > 0)
        {
            var firstVar = vs[0];
            cdnaChange = firstVar.GetPropertyOrNull("cdna_change")?.GetString();
            if (firstVar.GetPropertyOrNull("variation_loc") is { ValueKind: JsonValueKind.Array } locs
                && locs.GetArrayLength() > 0)
            {
                var loc = locs[0];
                chromosome = loc.GetPropertyOrNull("chr")?.GetString();
                assembly = loc.GetPropertyOrNull("assembly_name")?.GetString();
                // Prefer display_start/display_stop (exact, exome-friendly); fall back to start/stop.
                start = ParseLong(loc.GetPropertyOrNull("display_start"))
                        ?? ParseLong(loc.GetPropertyOrNull("start"));
                stop = ParseLong(loc.GetPropertyOrNull("display_stop"))
                       ?? ParseLong(loc.GetPropertyOrNull("stop"));
            }
        }

        // gene symbol from genes[0].
        string? geneSymbol = null;
        if (v.GetPropertyOrNull("genes") is { ValueKind: JsonValueKind.Array } genes
            && genes.GetArrayLength() > 0)
        {
            geneSymbol = genes[0].GetPropertyOrNull("symbol")?.GetString();
        }

        var proteinChange = v.GetPropertyOrNull("protein_change")?.GetString();

        // Classification: first non-empty across the three kinds.
        string? clinSig = null, reviewStatus = null, lastEvaluated = null;
        var conditions = new List<string>();
        foreach (var key in new[] { "germline_classification", "clinical_impact_classification", "oncogenicity_classification" })
        {
            if (v.GetPropertyOrNull(key) is not { ValueKind: JsonValueKind.Object } cls)
                continue;

            clinSig = cls.GetPropertyOrNull("description")?.GetString();
            reviewStatus = cls.GetPropertyOrNull("review_status")?.GetString();
            lastEvaluated = cls.GetPropertyOrNull("last_evaluated")?.GetString();

            if (cls.GetPropertyOrNull("trait_set") is { ValueKind: JsonValueKind.Array } ts)
            {
                foreach (var trait in ts.EnumerateArray())
                {
                    var name = trait.GetPropertyOrNull("trait_name")?.GetString();
                    if (name is not null) conditions.Add(name);
                }
            }

            if (!string.IsNullOrEmpty(clinSig)) break;
        }

        return new ClinVarRecord
        {
            VariationId = uid,
            Title = title,
            GeneSymbol = geneSymbol,
            ProteinChange = proteinChange,
            CdnaChange = cdnaChange,
            ClinicalSignificance = clinSig,
            ReviewStatus = reviewStatus,
            LastEvaluated = lastEvaluated,
            Conditions = conditions,
            Chromosome = chromosome,
            Start = start,
            Stop = stop,
            Assembly = assembly,
            Accession = accession,
            Url = $"https://www.ncbi.nlm.nih.gov/clinvar/variation/{uid}/",
        };
    }

    private static long? ParseLong(JsonElement? el)
        => el is { ValueKind: JsonValueKind.String } s && long.TryParse(s.GetString(), out var n) ? n : null;
}
