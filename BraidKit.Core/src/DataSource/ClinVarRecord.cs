namespace BraidKit.Core.DataSource;

/// <summary>
/// One ClinVar variation record. Unlike the generic <see cref="SeqRecord"/> (which models a
/// fetchable sequence), this captures the variant-centric dimensions ClinVar actually reports:
/// gene / protein change / cDNA change / clinical significance / review status / conditions /
/// genomic coordinates. Designed to complement <c>MutationAnalyzer</c> — after
/// <c>validate-mutation</c> tells you the coding effect, this tells you whether it is clinically
/// pathogenic and which diseases it is associated with.
/// </summary>
public sealed class ClinVarRecord
{
    /// <summary>ClinVar variation UID (e.g. "1277778").</summary>
    public required string VariationId { get; init; }

    /// <summary>Full title, e.g. "NM_000546.6(TP53):c.524G>A (p.Arg175His)".</summary>
    public string? Title { get; init; }

    /// <summary>HGNC gene symbol, e.g. "TP53".</summary>
    public string? GeneSymbol { get; init; }

    /// <summary>Short protein change, e.g. "R175H" (ClinVar's protein_change field).</summary>
    public string? ProteinChange { get; init; }

    /// <summary>cDNA change, e.g. "c.524G>A".</summary>
    public string? CdnaChange { get; init; }

    /// <summary>Clinical significance, e.g. "Pathogenic", "Likely pathogenic", "Benign".</summary>
    public string? ClinicalSignificance { get; init; }

    /// <summary>Review status, e.g. "reviewed by expert panel", "criteria provided, single submitter".</summary>
    public string? ReviewStatus { get; init; }

    /// <summary>Last evaluated date as returned by ClinVar, e.g. "2024/09/06".</summary>
    public string? LastEvaluated { get; init; }

    /// <summary>Associated conditions / trait names, e.g. ["Li-Fraumeni syndrome", "Breast cancer"].</summary>
    public IReadOnlyList<string> Conditions { get; init; } = [];

    /// <summary>Chromosome, e.g. "17".</summary>
    public string? Chromosome { get; init; }

    /// <summary>Genomic start (display_start when present, else start). 1-based.</summary>
    public long? Start { get; init; }

    /// <summary>Genomic stop (display_stop when present, else stop). 1-based.</summary>
    public long? Stop { get; init; }

    /// <summary>Assembly, e.g. "GRCh38".</summary>
    public string? Assembly { get; init; }

    /// <summary>ClinVar accession, e.g. "VCV000012374".</summary>
    public string? Accession { get; init; }

    /// <summary>Canonical ClinVar URL for the variation.</summary>
    public string? Url { get; init; }

    public override string ToString()
    {
        var lines = new List<string>
        {
            $"Variation: {VariationId}",
            "Database:  clinvar",
        };
        if (Title is not null) lines.Add($"Title:     {Title}");
        if (GeneSymbol is not null) lines.Add($"Gene:      {GeneSymbol}");
        if (ProteinChange is not null) lines.Add($"Protein:   {ProteinChange}");
        if (CdnaChange is not null) lines.Add($"cDNA:      {CdnaChange}");
        if (ClinicalSignificance is not null) lines.Add($"ClinSig:   {ClinicalSignificance}");
        if (ReviewStatus is not null) lines.Add($"Review:    {ReviewStatus}");
        if (LastEvaluated is not null) lines.Add($"Evaluated: {LastEvaluated}");
        if (Conditions.Count > 0) lines.Add($"Conditions:{(Conditions.Count > 0 ? " " + string.Join("; ", Conditions) : "")}");
        if (Chromosome is not null)
        {
            var loc = $"Location:  {Assembly ?? "?"}, chr{Chromosome}";
            if (Start is not null && Stop is not null) loc += $":{Start}-{Stop}";
            lines.Add(loc);
        }
        if (Accession is not null) lines.Add($"Accession: {Accession}");
        if (Url is not null) lines.Add($"URL:       {Url}");
        return string.Join("\n", lines);
    }
}
