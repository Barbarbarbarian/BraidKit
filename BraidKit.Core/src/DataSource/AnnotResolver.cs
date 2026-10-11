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

        return new ResolveResult(candidates, notes, organism);
    }
}
