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
        var appliedOrganism = request.Organism;

        // Auto-detect an inline Latin binomial ("Felis catus whole genome") and turn it into an
        // organism filter when the caller didn't pass one explicitly. Without this, NCBI ORs the
        // whole phrase and the results drown in off-species noise (82k hits led by E. coli for a
        // cat-genome query). The binomial is removed from the keyword part: filtering AND
        // keywording the same words just narrows nothing.
        var autoFilterApplied = false;
        if (string.IsNullOrEmpty(request.Organism)
            && OrganismFilter.TryExtract(request.Query, out var binomial, out var remainder))
        {
            appliedOrganism = binomial;
            term = remainder.Length > 0 ? remainder : binomial;
            autoFilterApplied = true;
        }

        if (!string.IsNullOrEmpty(appliedOrganism))
            term += $" AND {appliedOrganism}[Organism]";

        var queryParams = new Dictionary<string, string>
        {
            ["db"] = db,
            ["term"] = term,
            ["retmode"] = "json",
            ["retmax"] = request.MaxResults.ToString(),
        };

        var url = UrlBuilder.Build(ESearchUrl, queryParams);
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

        var warnings = DetectSpeciesMismatches(appliedOrganism, summaries);
        if (autoFilterApplied)
            warnings = [.. warnings, $"Auto-applied organism filter: {appliedOrganism} (detected in query). Pass --organism explicitly to override."];

        return new SeqSearchResult
        {
            TotalCount = totalCount,
            Records = summaries,
            Query = request.Query,
            Database = DatabaseName,
            Warnings = warnings,
        };
    }

    public async Task<SeqRecord?> FetchSequenceAsync(string id, FetchOptions? options = null)
    {
        var db = InferDbFromId(id);
        var seq = await FetchFastaAsync(db, id, options);
        if (seq is null) return null;

        var summary = await FetchSummariesAsync(db, [id]);
        var meta = summary.Count > 0 ? summary[0] : null;

        // A fetched sub-region is reflected in the accession so the saved FASTA and any
        // downstream output record where the sequence actually came from.
        var accession = options is { HasRegion: true }
            ? $"{id}:{options.Start ?? 1}-{options.Stop?.ToString() ?? "end"}"
            : id;

        return new SeqRecord
        {
            Accession = accession,
            Name = meta?.Name,
            Description = meta?.Description,
            Organism = meta?.Organism,
            Length = seq.Length,
            SequenceType = meta?.SequenceType,
            Url = $"https://www.ncbi.nlm.nih.gov/{db}/{id}",
            Database = DatabaseName,
            Sequence = seq,
            Warnings = DetectAccessionMismatch(id, meta?.Description, meta?.Name),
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

        var url = UrlBuilder.Build(ESummaryUrl, queryParams);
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

    /// <summary>
    /// Detect organism mismatches between the requested <paramref name="requestedOrganism"/> and
    /// the <see cref="SeqRecord.Organism"/> on each returned record. NCBI's organism filter
    /// (appended to the esearch term as <c>AND {Organism}[Organism]</c>) is loose: it can let
    /// non-matching organisms through when the query translation diverges from the web interface's
    /// behaviour (this is exactly the "wheat cDNA masquerading as human mRNA" trap we hit). When
    /// a mismatch is detected, we flag it as a soft warning rather than dropping the record — the
    /// user decides whether to trust the result.
    ///
    /// Matching is keyword-based (case-insensitive): "Homo sapiens" splits into [homo, sapiens] and
    /// a record matches if its Organism contains ANY of those tokens. This tolerates strain names
    /// ("Homo sapiens isolate X") while still catching off-species results ("Triticum aestivum").
    /// Returns an empty list when <paramref name="requestedOrganism"/> is null/empty (no constraint
    /// to violate) or every record matches.
    /// </summary>
    private static List<string> DetectSpeciesMismatches(
        string? requestedOrganism, IReadOnlyList<SeqRecord> records)
    {
        if (string.IsNullOrWhiteSpace(requestedOrganism) || records.Count == 0)
            return [];

        // Split the requested organism into lowercase tokens (skip trivial tokens like "sapiens"
        // is fine, but we skip very short ones like single letters to avoid false positives).
        var tokens = requestedOrganism
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.ToLowerInvariant())
            .Where(t => t.Length >= 3)
            .ToList();
        if (tokens.Count == 0) return [];

        var offending = records
            .Where(r => !string.IsNullOrWhiteSpace(r.Organism)
                        && !tokens.Any(t => r.Organism!.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .Select(r => r.Organism!)
            .Distinct()
            .ToList();

        if (offending.Count == 0) return [];

        var sample = string.Join(", ", offending.Take(3));
        return
        [
            $"Warning: requested organism '{requestedOrganism}', but {offending.Count} distinct other " +
            $"species appear in the results (e.g. {sample}). NCBI's organism filter may not have " +
            $"applied fully — verify the records before use."
        ];
    }

    /// <summary>
    /// Detect a mismatch between a RefSeq accession's prefix and its description text. RefSeq
    /// prefixes encode the record type by convention (NM_=mRNA, NR_=non-coding RNA, NC_=complete
    /// genome, NG_=genomic region, XM_/XR_=PREDICTED). When the description contradicts the prefix,
    /// it usually means the user passed a wrong accession or a wrong version — the "NR_003285
    /// wrong-version returned a 157bp fragment" trap we hit. The check is keyword-based and
    /// deliberately loose (it produces a warning, never blocks the record): some real records use
    /// non-standard wording, and a false alarm is much cheaper than a silent wrong-sequence fetch.
    ///
    /// Two policies, switched by prefix:
    /// <list type="bullet">
    /// <item><b>Positive</b> (NM_/NC_/NG_/XM_): the description MUST contain at least one expected
    /// keyword. If none appear → warning. Works because these record types use distinctive words.</item>
    /// <item><b>Negative</b> (NR_): NR_ records almost always contain "RNA" somewhere, so a positive
    /// match is too weak. Instead we flag descriptions containing protein/coding markers that a
    /// genuine non-coding record should NOT have. Verified against real NR_ titles (7SL RNA =
    /// "small cytoplasmic RNA", lncRNA = "long non-coding RNA", rRNA = "ribosomal RNA") — none of
    /// these trip the negative markers.</item>
    /// </list>
    /// </summary>
    private static List<string> DetectAccessionMismatch(string accession, string? description, string? name)
    {
        var upper = accession.ToUpperInvariant();
        // Only RefSeq accessions have a typed prefix. GenBank accessions (single letter + numbers,
        // e.g. L19088) carry no type information, so there is nothing to cross-check.
        if (!upper.StartsWith("NM_") && !upper.StartsWith("NR_") && !upper.StartsWith("NC_")
            && !upper.StartsWith("NG_") && !upper.StartsWith("XM_") && !upper.StartsWith("XR_"))
            return [];

        var text = $"{description} {name}";
        if (string.IsNullOrWhiteSpace(text)) return [];

        var textLower = text.ToLowerInvariant();
        string? warning = null;

        // Positive policy: description must contain at least one expected keyword, else warn.
        bool Positive(string label, string[] keywords) =>
            keywords.Any(k => textLower.Contains(k));

        // NR_ is special — its titles almost always contain "RNA", so we invert: flag if protein/
        // coding markers are PRESENT (a non-coding record should not look protein-coding).
        if (upper.StartsWith("NR_"))
        {
            var forbidden = new[] { "protein", " mrna", "messenger rna", "coding sequence" };
            if (forbidden.Any(k => textLower.Contains(k)))
                warning = $"accession '{accession}' has the non-coding RNA (NR_) prefix, but its " +
                          $"description looks protein-coding ('{description ?? name}') — possibly a " +
                          $"wrong accession/version. Verify before use.";
        }
        else
        {
            var (label, keywords) = upper switch
            {
                var p when p.StartsWith("NM_") => ("mRNA", new[] { "mrna" }),
                var p when p.StartsWith("NC_") => ("complete sequence",
                    new[] { "complete", "genome", "chromosome", "mitochondrion" }),
                var p when p.StartsWith("NG_") => ("genomic region", new[] { "genomic", "dna", "gene" }),
                var p when p.StartsWith("XM_") => ("PREDICTED mRNA", new[] { "predicted", "mrna" }),
                var p when p.StartsWith("XR_") => ("PREDICTED non-coding RNA",
                    new[] { "predicted", "non-coding", "noncoding" }),
                _ => ("", Array.Empty<string>()),
            };
            if (keywords.Length > 0 && !Positive(label, keywords))
                warning = $"accession '{accession}' has the {label} prefix, but its description " +
                          $"'{description ?? name}' does not contain the expected keywords " +
                          $"({string.Join("/", keywords)}). Possibly a wrong accession/version. " +
                          $"Verify before use.";
        }

        return warning is null ? [] : [$"Warning: {warning}"];
    }

    /// <summary>
    /// Fetch the GenBank flatfile (rettype=gb) for a nucleotide accession — the annotated record
    /// with FEATURES, /product and /translation qualifiers. Used by the annot pipeline (feature
    /// extraction) and by <c>fetch-seq --format genbank</c> (BK-8). <paramref name="options"/>
    /// narrows to a sub-region via efetch's native seq_start/seq_stop, same as FASTA fetches.
    /// </summary>
    public async Task<string> FetchGenBankTextAsync(string id, FetchOptions? options = null)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["db"] = "nucleotide",
            ["id"] = id,
            ["rettype"] = "gb",
            ["retmode"] = "text",
        };
        if (options is { HasRegion: true })
        {
            queryParams["seq_start"] = (options.Start ?? 1).ToString();
            if (options.Stop is not null)
                queryParams["seq_stop"] = options.Stop.Value.ToString();
        }
        var url = UrlBuilder.Build(EFetchUrl, queryParams);
        return await _http.GetStringAsync(url);
    }

    private async Task<string?> FetchFastaAsync(string db, string id, FetchOptions? options = null)
    {
        var queryParams = new Dictionary<string, string>
        {
            ["db"] = db,
            ["id"] = id,
            ["rettype"] = "fasta",
            ["retmode"] = "text",
        };

        // Sub-region fetch via efetch's native seq_start/seq_stop (1-based inclusive).
        // This is what makes 100+ Mb chromosomes feasible: fetch a slice instead of the
        // whole record (which takes minutes and gigabytes, or times out entirely).
        if (options is { HasRegion: true })
        {
            queryParams["seq_start"] = (options.Start ?? 1).ToString();
            if (options.Stop is not null)
                queryParams["seq_stop"] = options.Stop.Value.ToString();
        }

        var url = UrlBuilder.Build(EFetchUrl, queryParams);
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
