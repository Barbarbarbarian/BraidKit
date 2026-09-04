using System.Text;
using BraidKit.Core.DataSource;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

/// <summary>
/// Renders a curated UniProt feature table (see <see cref="UniProtService.FetchAnnotationsAsync"/>)
/// as grouped markdown. This is the "domain annotation" layer of the toolkit: identifiers and
/// coordinates are Swiss-Prot/Pfam-backed facts looked up online — deliberately NOT a de-novo
/// domain prediction, which needs profile HMMs and is out of scope.
/// </summary>
public static class AnnotAnalyzer
{
    /// <summary>Display categories, in report order. First match wins; unknown types fall
    /// through to "Other". Match order matters: "Compositional bias" contains "Region"-like
    /// words for some entry shapes, so exact/earlier matchers handle it first.</summary>
    private static readonly (string Title, Func<string, bool> Match)[] Categories =
    [
        ("Compositional bias", t => t.Contains("Compos", StringComparison.OrdinalIgnoreCase)),
        ("Domains & repeats", t => t is "Domain" or "Region" or "Repeat" or "Coiled coil"),
        ("Motifs", t => t is "Motif"),
        ("Maturation (chains & peptides)", t => t is "Chain" or "Peptide" or "Signal" or "Transit peptide" or "Propeptide"),
        ("Topology", t => t is "Transmembrane" or "Topological domain"),
        ("Active & binding sites", t => t is "Active site" or "Binding site" or "Site"),
        ("Disulfide bonds", t => t is "Disulfide bond"),
    ];

    public static string Analyze(SeqRecord record, IReadOnlyList<UniProtFeature> features)
    {
        var sb = new StringBuilder();

        var organism = string.IsNullOrEmpty(record.Organism) ? "" : $" [{record.Organism}]";
        var unit = record.SequenceType == "protein" ? "aa" : "nt";
        sb.AppendLine($"# {record.Accession} {record.Name}{organism} ({record.Length:N0} {unit}) — UniProt annotations");
        if (!string.IsNullOrEmpty(record.Url))
            sb.AppendLine($"  {record.Url}");
        sb.AppendLine();

        if (features.Count == 0)
        {
            sb.AppendLine("  No curated feature annotations.");
            return sb.ToString();
        }

        for (var c = 0; c < Categories.Length; c++)
        {
            var inCategory = features.Where(f => Categories[c].Match(f.Type)).ToList();
            if (inCategory.Count == 0) continue;
            inCategory.Sort((x, y) => x.Start != y.Start ? x.Start - y.Start : x.End - y.End);

            sb.AppendLine($"  {Categories[c].Title}");
            foreach (var f in inCategory)
            {
                var coords = f.Start == f.End ? $"{f.Start}" : $"{f.Start} - {f.End}";
                sb.AppendLine($"    {f.Type,-18} {coords,11}   {f.Description}");
            }
            sb.AppendLine();
        }

        var known = features.Where(f => Categories.Any(cat => cat.Match(f.Type))).Count();
        var unknown = features.Count - known;
        if (unknown > 0)
        {
            sb.AppendLine("  Other");
            foreach (var f in features.Where(f => !Categories.Any(cat => cat.Match(f.Type))))
            {
                var coords = f.Start == f.End ? $"{f.Start}" : $"{f.Start} - {f.End}";
                sb.AppendLine($"    {f.Type,-18} {coords,11}   {f.Description}");
            }
        }

        return sb.ToString();
    }
}
