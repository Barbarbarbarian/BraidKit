namespace BraidKit.Core.DataSource;

/// <summary>
/// Parameters for an NCBI BLAST submission. <see cref="Program"/> and <see cref="Database"/>
/// follow NCBI BLAST identifiers (e.g. <c>blastp</c> + <c>nr</c>); <see cref="Query"/> is the
/// FASTA string or bare sequence to search. Optional fields map 1:1 to NCBI URL API params.
/// </summary>
public sealed class BlastRequest
{
    /// <summary>BLAST program: blastn, blastp, blastx, tblastn, tblastx.</summary>
    public required string Program { get; init; }

    /// <summary>NCBI database, e.g. nr, nt, refseq_rna, swissprot.</summary>
    public required string Database { get; init; }

    /// <summary>Query sequence — FASTA (with optional &gt;header) or bare letters.</summary>
    public required string Query { get; init; }

    /// <summary>Expect value threshold (EXPECT). Default 10.</summary>
    public double Expect { get; init; } = 10.0;

    /// <summary>Max hits retained (HITLIST_SIZE). Default 50.</summary>
    public int HitlistSize { get; init; } = 50;

    /// <summary>Alignments to show in the report (ALIGNMENTS). Default 50.</summary>
    public int Alignments { get; init; } = 50;

    /// <summary>One-line descriptions to show (DESCRIPTIONS). Default 50.</summary>
    public int Descriptions { get; init; } = 50;

    /// <summary>NCBI ENTREZ query to filter the database, e.g. "Homo sapiens[Organism]".</summary>
    public string? EntrezQuery { get; init; }
}
