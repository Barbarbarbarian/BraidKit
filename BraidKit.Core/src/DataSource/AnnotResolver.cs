using System.Text.RegularExpressions;

namespace BraidKit.Core.DataSource;

/// <summary>
/// Resolves a GenBank nucleotide accession to UniProt protein candidates, so
/// <c>annot ncbi LC948067.1</c> can bridge the natural workflow gap (user has a nucleotide
/// record, wants curated UniProt annotations for its product).
///
/// Strategy, in order of precision:
///   1. Extract GeneID xrefs from the GenBank record's CDS features, then look UniProt up by
///      exact cross-reference (query: xref:GeneID-N) — precise, no name ambiguity.
///   2. Fallback: search UniProt by /gene symbol + organism text (looser, may miss).
/// Zero hits yields candidates=[]; the caller decides how to present single vs multiple.
/// </summary>
public static partial class AnnotResolver
{
    [GeneratedRegex(@"/db_xref=""GeneID:(\d+)""")]
    private static partial Regex GeneIdRegex();

    [GeneratedRegex(@"/gene=""([^""]+)""")]
    private static partial Regex GeneRegex();

    // Real GenBank flatfiles indent the ORGANISM line by two spaces — the anchor must
    // tolerate leading whitespace or organism extraction silently always fails.
    [GeneratedRegex(@"^\s*ORGANISM\s+(.+)$", RegexOptions.Multiline)]
    private static partial Regex OrganismRegex();

    [GeneratedRegex(@"/translation=""([^""]+)""")]
    private static partial Regex TranslationRegex();

    /// <summary>Length of the peptide slice used for UniProt peptide search (7–140 allowed; 50 is specific enough).</summary>
    private const int PeptideLength = 50;

    /// <summary>One UniProt candidate protein for the resolved nucleotide record.</summary>
    public sealed record Candidate(string Accession, string? Name, string? Gene, string? Organism);

    public sealed record ResolveResult(
        IReadOnlyList<Candidate> Candidates,
        IReadOnlyList<string> Notes,
        string? SourceOrganism);

    /// <summary>Max distinct GeneIDs to cross-reference (guards against chromosome-scale records).</summary>
    private const int MaxGeneIds = 10;

    public static async Task<ResolveResult> ResolveAsync(
        NcbiService ncbi, UniProtService uniprot, string nucleotideId)
    {
        var notes = new List<string>();

        var gbText = await ncbi.FetchGenBankTextAsync(nucleotideId);

        // CON master records (RefSeq chromosomes are component-joins) carry a FEATURES section
        // without the component-level gene/CDS entries — annot would quietly come back empty.
        // Surface it so the agent knows to target a component accession instead.
        if (gbText.Contains("\nCONTIG"))
            notes.Add("This accession is a CON master record (component-join): gene/CDS annotations " +
                      "live on the component records, not on this master — candidates here are likely " +
                      "empty. Fetch a component/WGS accession instead.");

        var geneIds = GeneIdRegex().Matches(gbText)
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .Take(MaxGeneIds)
            .ToList();
        var gene = GeneRegex().Matches(gbText).Select(m => m.Groups[1].Value).FirstOrDefault();
        var organism = OrganismRegex().Match(gbText) is { Success: true } om
            ? om.Groups[1].Value.Trim()
            : null;

        var candidates = new List<Candidate>();
        var seen = new HashSet<string>();

        // 1. Exact GeneID cross-reference — the precise path.
        foreach (var geneId in geneIds)
        {
            var result = await uniprot.SearchAsync(new SeqSearchRequest
            {
                Query = $"xref:GeneID-{geneId}",
                Database = "uniprot",
                MaxResults = 5,
            });
            foreach (var r in result.Records)
            {
                if (seen.Add(r.Accession))
                    candidates.Add(new Candidate(r.Accession, r.Name, gene, r.Organism));
            }
        }
        if (geneIds.Count > 0)
            notes.Add($"Cross-referenced {geneIds.Count} GeneID(s) from the GenBank record via UniProt xref.");

        // 2. Fallback: gene symbol + organism text search. NOTE: the UniProt query field is
        // organism_name — a bare "organism:" prefix returns HTTP 400 on the current REST API.
        if (candidates.Count == 0 && !string.IsNullOrEmpty(gene))
        {
            var query = $"gene:{gene}";
            if (!string.IsNullOrEmpty(organism))
                query += $" AND organism_name:\"{organism}\"";
            var result = await uniprot.SearchAsync(new SeqSearchRequest { Query = query, Database = "uniprot", MaxResults = 10 });
            foreach (var r in result.Records)
            {
                if (seen.Add(r.Accession))
                    candidates.Add(new Candidate(r.Accession, r.Name, gene, r.Organism));
            }
            notes.Add($"GeneID xref found no UniProt entries; fell back to gene name search (\"{gene}\").");
        }

        // 3. Sequence-based fallback (UniProt Peptide Search). This is what actually rescues the
        // VP1/VP2 naming mess: parvovirus VP2 is annotated inside the VP1 entry, so NO text query
        // for "VP2" can find it — but a 50-aa slice of the concept translation IS a substring of
        // the VP1/VP2 polyprotein. Take the middle slice, not the N-term: signal peptides and
        // initiator-M processing make the first residues unreliable.
        if (candidates.Count == 0)
        {
            var translation = TranslationRegex().Matches(gbText)
                .Select(m => new string(m.Groups[1].Value.Where(char.IsLetter).ToArray()))
                .FirstOrDefault(t => t.Length >= PeptideLength);
            if (translation is not null)
            {
                var mid = (translation.Length - PeptideLength) / 2;
                var peptide = translation.Substring(mid, PeptideLength);
                try
                {
                    // Independent short timeout: the peptide-search service has been observed
                    // returning 503/hanging for minutes; annot must degrade, not freeze.
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    var accessions = await PeptideSearchAsync(uniprot.HttpClient, peptide, cts.Token);
                    notes.Add($"Gene name search found nothing; fell back to UniProt peptide search " +
                              $"({PeptideLength}-aa slice of the concept translation).");
                    foreach (var acc in accessions)
                    {
                        try
                        {
                            var annot = await uniprot.FetchAnnotationsAsync(acc);
                            if (seen.Add(acc))
                                candidates.Add(new Candidate(acc, annot.Record.Name, gene, annot.Record.Organism));
                        }
                        catch { /* accession from peptide search that no longer resolves — skip */ }
                    }
                }
                catch (OperationCanceledException)
                {
                    notes.Add("Peptide-search fallback timed out (service slow or down); skipped.");
                }
                catch (Exception ex)
                {
                    notes.Add($"Peptide-search fallback unavailable ({ex.Message.Split('\n')[0]}); skipped.");
                }
            }
            else
            {
                notes.Add("No /translation qualifier in the GenBank record — sequence fallback unavailable.");
            }
        }

        return new ResolveResult(candidates, notes, organism);
    }

    /// <summary>
    /// Query the UniProt Peptide Search API (exact substring match over all UniProtKB proteins).
    /// The documented call is a POST that either returns accessions directly or redirects to a
    /// job URL that <see cref="HttpClient"/> follows automatically. Returns Swiss-Prot accessions
    /// only (spOnly) — curated entries are what annot displays anyway.
    /// NOTE (2026-06): the service has been observed down (GET 405 on asyncrest, POST hang,
    /// 503 across servlet paths). Callers must wrap this with a timeout and degrade gracefully.
    /// </summary>
    private static async Task<List<string>> PeptideSearchAsync(HttpClient http, string peptide, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["peps"] = peptide,
            ["spOnly"] = "true",
            ["lEQi"] = "off",
        });
        using var response = await http.PostAsync(
            "https://peptidesearch.uniprot.org/asyncrest", content, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return body
            .Split(new[] { ',', '\n', '\r', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length is >= 6 and <= 10 && s.All(char.IsLetterOrDigit))
            .Distinct()
            .Take(10)
            .ToList();
    }
}
