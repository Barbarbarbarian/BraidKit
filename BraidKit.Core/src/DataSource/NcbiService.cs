using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace BraidKit.Core.DataSource;

public sealed class NcbiService : ISequenceService
{
    private const string ESearchUrl = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esearch.fcgi";
    private const string EFetchUrl = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/efetch.fcgi";
    private const string ESummaryUrl = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esummary.fcgi";

    private readonly HttpClient _http;

    public string DatabaseName => "ncbi";

    public NcbiService(HttpClient http)
    {
        _http = http;
    }

    public async Task<SeqSearchResult> SearchAsync(SeqSearchRequest request)
    {
        var db = ResolveDb(request.Query);
        var term = request.Query;
        if (!string.IsNullOrEmpty(request.Organism))
            term += $" AND {request.Organism}[Organism]";

        var queryParams = new Dictionary<string, string>
        {
            ["db"] = db,
            ["term"] = term,
            ["retmode"] = "json",
            ["retmax"] = request.MaxResults.ToString(),
        };

        var url = BuildUrl(ESearchUrl, queryParams);
        var response = await _http.GetFromJsonAsync(url, ESearchJsonContext.Default.ESearchResponse);

        if (response?.ESearchResult?.IdList is null || response.ESearchResult.IdList.Count == 0)
        {
            return new SeqSearchResult
            {
                TotalCount = 0,
                Records = [],
                Query = request.Query,
                Database = DatabaseName,
            };
        }

        var ids = response.ESearchResult.IdList;
        var totalCount = response.ESearchResult.Count;
        var summaries = await FetchSummariesAsync(db, ids);

        return new SeqSearchResult
        {
            TotalCount = totalCount,
            Records = summaries,
            Query = request.Query,
            Database = DatabaseName,
        };
    }

    public async Task<SeqRecord?> FetchSequenceAsync(string id)
    {
        var db = InferDbFromId(id);
        var seq = await FetchFastaAsync(db, id);
        if (seq is null) return null;

        var summary = await FetchSummariesAsync(db, [id]);
        var meta = summary.Count > 0 ? summary[0] : null;

        return new SeqRecord
        {
            Accession = id,
            Name = meta?.Name,
            Description = meta?.Description,
            Organism = meta?.Organism,
            Length = seq.Length,
            SequenceType = meta?.SequenceType,
            Url = $"https://www.ncbi.nlm.nih.gov/{db}/{id}",
            Database = DatabaseName,
            Sequence = seq,
        };
    }

    private async Task<IReadOnlyList<SeqRecord>> FetchSummariesAsync(string db, IReadOnlyList<string> ids)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["db"] = db,
            ["id"] = string.Join(",", ids),
            ["retmode"] = "json",
        };

        var url = BuildUrl(ESummaryUrl, queryParams);
        var json = await _http.GetStringAsync(url);

        var records = new List<SeqRecord>();
        using var doc = JsonDocument.Parse(json);
        var resultNode = doc.RootElement.GetProperty("result");

        if (!resultNode.TryGetProperty("uids", out var uids)) return records;

        foreach (var uid in uids.EnumerateArray())
        {
            var uidStr = uid.GetString()!;
            if (!resultNode.TryGetProperty(uidStr, out var item)) continue;

            var accession = item.GetPropertyOrNull("accessionversion")?.GetString()
                            ?? item.GetPropertyOrNull("caption")?.GetString()
                            ?? uidStr;

            records.Add(new SeqRecord
            {
                Accession = accession,
                Name = item.GetPropertyOrNull("title")?.GetString(),
                Description = item.GetPropertyOrNull("title")?.GetString(),
                Organism = item.GetPropertyOrNull("organism")?.GetString(),
                Length = item.GetPropertyOrNull("slen")?.GetInt32() ?? 0,
                SequenceType = item.GetPropertyOrNull("moltype")?.GetString(),
                Url = $"https://www.ncbi.nlm.nih.gov/{db}/{accession}",
                Database = DatabaseName,
            });
        }

        return records;
    }

    private async Task<string?> FetchFastaAsync(string db, string id)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["db"] = db,
            ["id"] = id,
            ["rettype"] = "fasta",
            ["retmode"] = "text",
        };

        var url = BuildUrl(EFetchUrl, queryParams);
        var text = await _http.GetStringAsync(url);

        if (string.IsNullOrWhiteSpace(text)) return null;

        // Require a real FASTA record (a '>' header line plus at least one sequence line).
        // The old `text.Contains("Error")` heuristic both dropped legitimate sequences whose
        // header/sequence happened to contain the word "Error" and let non-FASTA error pages
        // (HTTP 200 JSON/HTML) through as garbage sequence. No header => not FASTA => null.
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var hasHeader = lines.Any(l => l.StartsWith('>'));
        var seqLines = lines.Where(l => !l.StartsWith('>')).ToList();
        if (!hasHeader || seqLines.Count == 0) return null;
        return string.Join("", seqLines);
    }

    private static string ResolveDb(string query)
    {
        var upper = query.ToUpperInvariant();
        if (upper.StartsWith("NM_") || upper.StartsWith("NC_") || upper.StartsWith("XR_") ||
            upper.StartsWith("NT_") || upper.StartsWith("NW_") || upper.StartsWith("NG_") ||
            upper.StartsWith("AJ") || upper.StartsWith("AF") || upper.StartsWith("AY") ||
            upper.StartsWith("DQ") || upper.StartsWith("EU") || upper.StartsWith("FJ") ||
            upper.StartsWith("GQ") || upper.StartsWith("HM") || upper.StartsWith("JQ") ||
            upper.StartsWith("KC") || upper.StartsWith("KF") || upper.StartsWith("KJ") ||
            upper.StartsWith("KP") || upper.StartsWith("KT") || upper.StartsWith("KU") ||
            upper.StartsWith("KY") || upper.StartsWith("LC") || upper.StartsWith("MF") ||
            upper.StartsWith("MH") || upper.StartsWith("MK") || upper.StartsWith("MN") ||
            upper.StartsWith("MT") || upper.StartsWith("MW") || upper.StartsWith("MZ") ||
            upper.StartsWith("OL") || upper.StartsWith("ON") || upper.StartsWith("OP") ||
            upper.StartsWith("OQ") || upper.StartsWith("OR") || upper.StartsWith("PQ"))
            return "nucleotide";

        if (upper.StartsWith("P") && upper.Length <= 7 && char.IsDigit(upper[1]))
            return "protein";

        if (upper.Contains("PROTEIN") || upper.Contains("AMINO"))
            return "protein";

        return "nucleotide";
    }

    private static string InferDbFromId(string id)
    {
        var upper = id.ToUpperInvariant();
        if (upper.StartsWith("P") && char.IsDigit(upper[1]))
            return "protein";
        return "nucleotide";
    }

    private static string BuildUrl(string baseUrl, Dictionary<string, string> queryParams)
    {
        var query = string.Join("&", queryParams.Select(kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        return $"{baseUrl}?{query}";
    }
}

[JsonSerializable(typeof(ESearchResponse))]
internal partial class ESearchJsonContext : JsonSerializerContext { }

internal class ESearchResponse
{
    [JsonPropertyName("esearchresult")]
    public ESearchResult? ESearchResult { get; set; }
}

internal class ESearchResult
{
    [JsonPropertyName("count")]
    public string? CountRaw { get; set; }

    [JsonPropertyName("idlist")]
    public List<string>? IdList { get; set; }

    [JsonIgnore]
    public int Count => int.TryParse(CountRaw, out var c) ? c : 0;
}

internal static class JsonElementExt
{
    public static JsonElement? GetPropertyOrNull(this JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop) ? prop : null;
    }
}
