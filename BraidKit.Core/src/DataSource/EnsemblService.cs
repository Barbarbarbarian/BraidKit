using System.Text.Json;

namespace BraidKit.Core.DataSource;

public sealed class EnsemblService : ISequenceService
{
    private const string RestBase = "https://rest.ensembl.org";

    private readonly HttpClient _http;

    public string DatabaseName => "ensembl";

    public EnsemblService(HttpClient http)
    {
        _http = http;
    }

    public async Task<SeqSearchResult> SearchAsync(SeqSearchRequest request)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["q"] = request.Query,
            ["content"] = "sequence",
            ["feature"] = "gene",
            ["page_size"] = request.MaxResults.ToString(),
        };

        if (!string.IsNullOrEmpty(request.Organism))
        {
            var species = await ResolveSpecies(request.Organism);
            if (species is not null)
                queryParams["species"] = species;
        }

        var url = BuildUrl($"{RestBase}/api/search", queryParams);
        var json = await _http.GetStringAsync(url);

        var records = new List<SeqRecord>();
        using var doc = JsonDocument.Parse(json);

        var root = doc.RootElement;
        if (!root.TryGetProperty("hits", out var hitsArr))
            return new SeqSearchResult { TotalCount = 0, Records = [], Query = request.Query, Database = DatabaseName };

        foreach (var hit in hitsArr.EnumerateArray())
        {
            var id = hit.GetPropertyOrNull("id")?.GetString() ?? "";
            var name = hit.GetPropertyOrNull("name")?.GetString();
            var desc = hit.GetPropertyOrNull("description")?.GetString();
            var speciesName = hit.GetPropertyOrNull("species")?.GetString();

            records.Add(new SeqRecord
            {
                Accession = id,
                Name = name,
                Description = desc,
                Organism = speciesName,
                Length = 0,
                SequenceType = "dna",
                Url = $"https://www.ensembl.org/id/{id}",
                Database = DatabaseName,
            });
        }

        // Ensembl exposes the full match count as "possible_total"; fall back to the page
        // size when the field is absent (older endpoints / format variants).
        int totalCount = records.Count;
        if (root.TryGetProperty("possible_total", out var pt) && pt.TryGetInt32(out var ptv) && ptv > totalCount)
            totalCount = ptv;

        return new SeqSearchResult
        {
            TotalCount = totalCount,
            Records = records,
            Query = request.Query,
            Database = DatabaseName,
        };
    }

    public async Task<SeqRecord?> FetchSequenceAsync(string id)
    {
        var url = $"{RestBase}/sequence/id/{Uri.EscapeDataString(id)}?content-type=application/json";
        var json = await _http.GetStringAsync(url);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            if (root.GetArrayLength() == 0) return null;
            root = root[0];
        }

        var seq = root.GetPropertyOrNull("seq")?.GetString();
        if (seq is null) return null;

        var accession = root.GetPropertyOrNull("id")?.GetString() ?? id;
        var desc = root.GetPropertyOrNull("desc")?.GetString();
        // version may be absent or (on some endpoints) a string; only accept a real number.
        int? version = null;
        if (root.GetPropertyOrNull("version") is { ValueKind: JsonValueKind.Number } vp && vp.TryGetInt32(out var vv))
            version = vv;

        return new SeqRecord
        {
            Accession = version > 0 ? $"{accession}.{version}" : accession,
            Name = desc,
            Description = desc,
            Organism = null,
            Length = seq.Length,
            SequenceType = "dna",
            Url = $"https://www.ensembl.org/id/{accession}",
            Database = DatabaseName,
            Sequence = seq,
        };
    }

    private async Task<string?> ResolveSpecies(string organism)
    {
        try
        {
            var url = $"{RestBase}/api/info/species?content-type=application/json";
            var json = await _http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("species", out var speciesArr)) return null;

            var lower = organism.ToLowerInvariant();
            foreach (var sp in speciesArr.EnumerateArray())
            {
                var name = sp.GetPropertyOrNull("name")?.GetString()?.ToLowerInvariant();
                var common = sp.GetPropertyOrNull("common_name")?.GetString()?.ToLowerInvariant();
                var display = sp.GetPropertyOrNull("display_name")?.GetString()?.ToLowerInvariant();

                if (name == lower || common?.Contains(lower) == true || display?.Contains(lower) == true)
                    return sp.GetPropertyOrNull("name")?.GetString();
            }
        }
        catch { }

        return null;
    }

    private static string BuildUrl(string baseUrl, Dictionary<string, string> queryParams)
    {
        var query = string.Join("&", queryParams.Select(kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        return $"{baseUrl}?{query}";
    }
}
