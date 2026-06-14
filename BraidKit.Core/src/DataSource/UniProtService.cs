using System.Text.Json;

namespace BraidKit.Core.DataSource;

public sealed class UniProtService : ISequenceService
{
    private const string RestBase = "https://rest.uniprot.org";

    private readonly HttpClient _http;

    public string DatabaseName => "uniprot";

    public UniProtService(HttpClient http)
    {
        _http = http;
    }

    public async Task<SeqSearchResult> SearchAsync(SeqSearchRequest request)
    {
        var query = request.Query;
        if (!string.IsNullOrEmpty(request.Organism))
            query += $" AND (organism_name:\"{request.Organism}\")";

        // Default to Swiss-Prot reviewed entries only (manually curated, far fewer wrong hits).
        // The user can override by including "reviewed:false" in their query.
        if (!query.Contains("reviewed:", StringComparison.OrdinalIgnoreCase))
            query = $"({query}) AND reviewed:true";

        var queryParams = new Dictionary<string, string>
        {
            ["query"] = query,
            ["format"] = "json",
            ["size"] = request.MaxResults.ToString(),
            ["fields"] = "accession,protein_name,gene_names,organism_name,length,sequence",
        };

        var url = UrlBuilder.Build($"{RestBase}/uniprotkb/search", queryParams);
        var json = await _http.GetStringAsync(url);

        var records = new List<SeqRecord>();
        using var doc = JsonDocument.Parse(json);

        var root = doc.RootElement;
        // UniProt REST returns {"results":[...]} (with an optional "pageInfo"); some legacy
        // endpoints return a bare array. Handle both shapes.
        JsonElement resultsElement = default;
        if (root.ValueKind == JsonValueKind.Array)
            resultsElement = root;
        else if (root.ValueKind == JsonValueKind.Object
                 && root.TryGetProperty("results", out var arr)
                 && arr.ValueKind == JsonValueKind.Array)
            resultsElement = arr;

        if (resultsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in resultsElement.EnumerateArray())
                records.Add(ParseRecord(item));
        }

        return new SeqSearchResult
        {
            TotalCount = records.Count,
            Records = records,
            Query = request.Query,
            Database = DatabaseName,
        };
    }

    public async Task<SeqRecord?> FetchSequenceAsync(string id)
    {
        var url = $"{RestBase}/uniprotkb/{Uri.EscapeDataString(id)}?format=json&fields=accession,protein_name,gene_names,organism_name,length,sequence";
        var json = await _http.GetStringAsync(url);

        using var doc = JsonDocument.Parse(json);
        return ParseRecord(doc.RootElement);
    }

    private SeqRecord ParseRecord(JsonElement item)
    {
        var accession = item.GetPropertyOrNull("primaryAccession")?.GetString() ?? "";
        var proteinName = item.GetPropertyOrNull("proteinDescription")?
            .GetPropertyOrNull("recommendedName")?
            .GetPropertyOrNull("fullName")?
            .GetPropertyOrNull("value")?.GetString();

        // Extract gene name (e.g. "POLD1") — the most identifiable label for researchers.
        string? geneName = null;
        if (item.GetPropertyOrNull("genes") is { ValueKind: JsonValueKind.Array } genes)
        {
            foreach (var gene in genes.EnumerateArray())
            {
                geneName = gene.GetPropertyOrNull("geneName")?.GetPropertyOrNull("value")?.GetString();
                if (geneName is not null) break;
            }
        }

        var organism = item.GetPropertyOrNull("organism")?
            .GetPropertyOrNull("scientificName")?.GetString();

        var seqNode = item.GetPropertyOrNull("sequence");
        var length = seqNode?.GetPropertyOrNull("length")?.GetInt32() ?? 0;
        var sequence = seqNode?.GetPropertyOrNull("value")?.GetString();

        return new SeqRecord
        {
            Accession = accession,
            Name = geneName ?? proteinName ?? accession,
            Description = proteinName,
            Organism = organism,
            Length = length,
            SequenceType = "protein",
            Url = $"https://www.uniprot.org/uniprotkb/{accession}",
            Database = DatabaseName,
            Sequence = sequence,
        };
    }

}
