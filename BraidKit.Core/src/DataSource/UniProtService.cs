using System.Text.Json;

namespace BraidKit.Core.DataSource;

/// <summary>One UniProt feature annotation: Domain / Region / Repeat / Motif / Chain /
/// Signal / Active site / Binding site / Disulfide bond / ... with 1-based coordinates.</summary>
public sealed record UniProtFeature(string Type, string? Description, int Start, int End);

/// <summary>The annotated entry: the standard sequence record plus its feature table.</summary>
public sealed record UniProtAnnotation(SeqRecord Record, IReadOnlyList<UniProtFeature> Features);

public sealed class UniProtService : ISequenceService
{
    private const string RestBase = "https://rest.uniprot.org";

    // Flat-field vocabulary follows the FT line keys (ACT_SITE → ft_act_site, COMPBIAS →
    // ft_compbias, PROPEP → ft_propep). Names like ft_active / ft_compositionally_biased
    // are rejected by the API — verified against the live endpoint.
    private const string FeatureFields =
        "accession,protein_name,organism_name,length,sequence," +
        "ft_domain,ft_region,ft_repeat,ft_motif,ft_coiled,ft_chain,ft_peptide,ft_signal," +
        "ft_transmem,ft_topo_dom,ft_act_site,ft_binding,ft_site,ft_disulfid,ft_propep,ft_compbias";

    private readonly HttpClient _http;

    /// <summary>Exposed for sibling services (AnnotResolver's peptide-search fallback) that
    /// hit other UniProt-hosted endpoints on the same connection pool.</summary>
    public HttpClient HttpClient => _http;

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

    public async Task<SeqRecord?> FetchSequenceAsync(string id, FetchOptions? options = null)
    {
        if (options is { HasRegion: true })
            throw new NotSupportedException(
                "UniProt fetches do not support --region. Full record only.");

        var url = $"{RestBase}/uniprotkb/{Uri.EscapeDataString(id)}?format=json&fields=accession,protein_name,gene_names,organism_name,length,sequence";
        var json = await _http.GetStringAsync(url);

        using var doc = JsonDocument.Parse(json);
        return ParseRecord(doc.RootElement);
    }

    /// <summary>
    /// Fetch the curated feature table of one entry (Swiss-Prot annotations, including the
    /// Pfam/PROSITE-backed Domain lines, active sites, chains, disulfides, ...). Positions
    /// are 1-based. Entries with a null/absent feature coordinate (rare malformed rows) are
    /// skipped rather than rejected.
    /// </summary>
    public async Task<UniProtAnnotation> FetchAnnotationsAsync(string id)
    {
        var url = $"{RestBase}/uniprotkb/{Uri.EscapeDataString(id)}?format=json&fields={FeatureFields}";
        var json = await _http.GetStringAsync(url);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var record = ParseRecord(root);

        var features = new List<UniProtFeature>();
        if (root.GetPropertyOrNull("features") is { ValueKind: JsonValueKind.Array } arr)
        {
            foreach (var f in arr.EnumerateArray())
            {
                var type = f.GetPropertyOrNull("type")?.GetString();
                if (string.IsNullOrEmpty(type)) continue;

                var loc = f.GetPropertyOrNull("location");
                var start = Position(loc?.GetPropertyOrNull("start"));
                var end = Position(loc?.GetPropertyOrNull("end"));
                if (start is null || end is null) continue;

                features.Add(new UniProtFeature(type!, f.GetPropertyOrNull("description")?.GetString(), start.Value, end.Value));
            }
        }

        return new UniProtAnnotation(record, features);
    }

    private static int? Position(JsonElement? node)
    {
        var value = node?.GetPropertyOrNull("value");
        return value is { ValueKind: JsonValueKind.Number } v ? v.GetInt32() : null;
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
