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

    // Ensembl REST has NO free-text search endpoint (/api/search and /search return 404 —
    // verified 2026-06). Text search exists only on the www.ensembl.org website (HTML).
    // The closest REST capability is symbol lookup: GET /lookup/symbol/:species/:symbol,
    // which requires a species. So SearchAsync maps a query to (species, symbol):
    //   - organism from --organism, or auto-extracted from an inline Latin binomial
    //   - the remaining query text must be a single gene symbol
    // Anything else returns a structured, friendly error — never a raw exception.
    public async Task<SeqSearchResult> SearchAsync(SeqSearchRequest request)
    {
        // Resolve the species: explicit --organism wins, else an inline binomial.
        string? binomial = null;
        var queryText = request.Query;
        if (!string.IsNullOrEmpty(request.Organism))
        {
            binomial = request.Organism;
        }
        else if (OrganismFilter.TryExtract(request.Query, out var b, out var rest))
        {
            binomial = b;
            queryText = rest;
        }

        if (binomial is null)
        {
            throw new InvalidOperationException(
                "Ensembl lookups need a species. Pass --organism (e.g. --organism \"Felis catus\") " +
                "or include the Latin binomial in the query (e.g. \"Felis catus TFRC\"). " +
                "Note: Ensembl supports gene-symbol lookups only — for free-text search use ncbi or uniprot.");
        }

        var symbol = queryText.Trim();
        if (symbol.Length == 0 || symbol.Contains(' '))
        {
            throw new InvalidOperationException(
                $"Ensembl lookups match a single gene symbol, but got \"{symbol}\". " +
                "Example: search-seq ensembl \"TFRC\" --organism \"Felis catus\". " +
                "For free-text search use ncbi or uniprot.");
        }

        var species = await ResolveSpecies(binomial);
        if (species is null)
            species = OrganismFilter.ToEnsemblSpecies(binomial);

        var url = $"{RestBase}/lookup/symbol/{Uri.EscapeDataString(species)}/{Uri.EscapeDataString(symbol)}?content-type=application/json";
        string json;
        try
        {
            json = await _http.GetStringAsync(url);
        }
        catch (HttpRequestException hre) when (
            hre.StatusCode == System.Net.HttpStatusCode.NotFound ||
            hre.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            // Unknown symbol/species is a normal empty result, not an error. Ensembl's lookup
            // returns 404 for unknown species but 400 for a symbol that matches nothing.
            return new SeqSearchResult { TotalCount = 0, Records = [], Query = request.Query, Database = DatabaseName };
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var id = root.GetPropertyOrNull("id")?.GetString() ?? "";
        if (id.Length == 0)
            return new SeqSearchResult { TotalCount = 0, Records = [], Query = request.Query, Database = DatabaseName };

        // The lookup response carries gene coordinates, not a sequence length — derive the
        // locus span (end - start + 1) so Length stays informative.
        long? locusLength = null;
        if (root.GetPropertyOrNull("start")?.GetInt64() is var s && s is not null
            && root.GetPropertyOrNull("end")?.GetInt64() is var e && e is not null)
            locusLength = e - s + 1;

        var record = new SeqRecord
        {
            Accession = id,
            Name = root.GetPropertyOrNull("display_name")?.GetString() ?? symbol,
            Description = root.GetPropertyOrNull("description")?.GetString(),
            Organism = binomial,
            Length = (int)(locusLength ?? 0),
            SequenceType = "dna",
            Url = $"https://www.ensembl.org/id/{id}",
            Database = DatabaseName,
        };

        return new SeqSearchResult
        {
            TotalCount = 1,
            Records = [record],
            Query = request.Query,
            Database = DatabaseName,
        };
    }

    public async Task<SeqRecord?> FetchSequenceAsync(string id, FetchOptions? options = null)
    {
        var url = $"{RestBase}/sequence/id/{Uri.EscapeDataString(id)}?content-type=application/json";
        if (options is { HasRegion: true })
        {
            // Ensembl's sequence endpoint takes start/end (1-based inclusive).
            url += $"&start={options.Start ?? 1}";
            if (options.Stop is not null)
                url += $"&end={options.Stop.Value}";
        }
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

}
