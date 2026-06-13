using System.Text;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.IO;

public sealed class GenBankRecord
{
    public string? Locus { get; set; }
    public int SequenceLength { get; set; }
    public string? MoleculeType { get; set; }
    public string? Topology { get; set; }
    public string? Division { get; set; }
    public DateOnly? Date { get; set; }
    public string? Definition { get; set; }
    public string? Accession { get; set; }
    public string? Version { get; set; }
    public string? Organism { get; set; }
    public byte[] Sequence { get; set; } = [];
    public SequenceType Type { get; set; }
    public List<GenBankFeature> Features { get; set; } = [];

    /// <summary>NCBI translation-table number from the first CDS /transl_table= qualifier, if any.</summary>
    public int? TranslTable { get; set; }

    public SequenceRecord ToSequenceRecord() =>
        new(Header, Sequence, type: Type,
            geneticCode: TranslTable.HasValue ? GeneticCode.FromNcbiTable(TranslTable.Value) : null);

    public string Header =>
        $"{Accession ?? Locus ?? "unknown"} {Definition ?? ""}".Trim();
}

public sealed class GenBankFeature
{
    public string Type { get; set; } = "";
    public string Location { get; set; } = "";
    public Dictionary<string, string> Qualifiers { get; set; } = [];

    public string? Gene => Qualifiers.TryGetValue("gene", out var v) ? v : null;
    public string? Product => Qualifiers.TryGetValue("product", out var v) ? v : null;
    public string? ProteinId => Qualifiers.TryGetValue("protein_id", out var v) ? v : null;
    public string? Translation => Qualifiers.TryGetValue("translation", out var v) ? v : null;
    public string? Note => Qualifiers.TryGetValue("note", out var v) ? v : null;
}
