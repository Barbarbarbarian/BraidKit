using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class MutationAnalyzer
{
    public static string Analyze(string filePath, int[] positions, char[] refs, char[] alts, int start = 0, int end = 0, bool cds = false)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            // Read the full genome first (always use genome coordinates)
            var records = SequenceReader.ReadRegion(filePath, start, end).ToList();
            if (records.Count == 0) return "Error: No sequences found.";

            var sb = new StringBuilder();
            sb.AppendLine("# Mutation Validation Report");
            sb.AppendLine($"  Genome: {Path.GetFileName(filePath)}");
            sb.AppendLine($"  Mutations: {positions.Length}");
            sb.AppendLine($"  CDS auto-detect: {(cds ? "enabled" : "no")}");
            sb.AppendLine(new string('-', 60));
            sb.AppendLine();

            foreach (var record in records)
            {
                var header = record.Header ?? "seq";
                var genome = record.Sequence;

                if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
                {
                    sb.AppendLine($"  [{header}] Error: not a DNA/RNA sequence\n");
                    continue;
                }

                var regionStart = start > 0 ? start : 1;
                sb.AppendLine($"  Target: {header}");
                sb.AppendLine($"  Length: {genome.Length:N0} bp (genome coordinates)");

                // Detect CDS if requested (on the full genome, not the trimmed region)
                (int cdsStart, int cdsEnd, int cdsFrame)? cdsResult = null;
                if (cds)
                {
                    cdsResult = SequenceReader.DetectCds(genome);
                    if (cdsResult is not null)
                    {
                        var (cs, ce, cf) = cdsResult.Value;
                        sb.AppendLine($"  CDS: frame +{cf + 1}, nt {cs + regionStart}-{ce + regionStart - 1} ({ce - cs + 1}bp, {(ce - cs + 1) / 3}aa)");
                    }
                    else
                    {
                        sb.AppendLine($"  CDS: none (no ORF >= 300bp)");
                    }
                }

                sb.AppendLine();

                for (int m = 0; m < positions.Length; m++)
                {
                    var pos = positions[m]; // 1-based genome coordinate
                    var r = char.ToUpperInvariant(refs[m]);
                    var a = char.ToUpperInvariant(alts[m]);

                    // Convert genome coordinate to array index
                    var genomeIdx = pos - regionStart;

                    sb.AppendLine($"  Mutation #{m + 1}: nt {pos:N0}  {r} → {a}");

                    // Validate position
                    if (genomeIdx < 0 || genomeIdx >= genome.Length)
                    {
                        sb.AppendLine($"  Status: ERROR — position {pos} out of range ({regionStart}-{regionStart + genome.Length - 1})");
                        sb.AppendLine();
                        continue;
                    }

                    // Check if mutation falls within CDS (using genome coordinates)
                    if (cdsResult is not null)
                    {
                        var (cs, ce, cf) = cdsResult.Value;
                        // Adjust CDS coordinates to be relative to the genome (accounting for region start)
                        var absCdsStart = cs + regionStart - 1;
                        var absCdsEnd = ce + regionStart - 1;

                        if (pos < absCdsStart || pos > absCdsEnd)
                        {
                            sb.AppendLine($"  Status: NONCODING — outside CDS ({absCdsStart}-{absCdsEnd})");
                            sb.AppendLine();
                            continue;
                        }

                        // Position within CDS (0-based, from CDS start)
                        var cdsPos = pos - absCdsStart;
                        // Reading frame within CDS
                        var readingFrameStart = cs + cf;
                        // Distance from reading frame start
                        var relativePos = cdsPos;
                        var codonIndex = relativePos / 3;
                        var residueInCodon = relativePos % 3;
                        var codonStartInGenome = readingFrameStart + codonIndex * 3;

                        if (codonStartInGenome + 2 >= genome.Length)
                        {
                            sb.AppendLine($"  Status: ERROR — codon extends beyond genome");
                            sb.AppendLine();
                            continue;
                        }

                        // Get the original codon
                        var codon = new byte[3];
                        codon[0] = genome[codonStartInGenome];
                        codon[1] = genome[codonStartInGenome + 1];
                        codon[2] = genome[codonStartInGenome + 2];

                        var originalAa = TranslationTable.TranslateCodon(codon);
                        var originalAaChar = originalAa < 23 ? AminoAcidHelper.GetChar(originalAa) : '?';

                        // Build the mutated codon
                        var mutatedCodon = new byte[3];
                        Array.Copy(codon, mutatedCodon, 3);

                        var refByte = NucleotideHelper.FromChar(r);
                        var altByte = NucleotideHelper.FromChar(a);

                        if (refByte == byte.MaxValue)
                        {
                            sb.AppendLine($"  Status: ERROR — invalid reference base '{r}'");
                            sb.AppendLine();
                            continue;
                        }
                        if (altByte == byte.MaxValue)
                        {
                            sb.AppendLine($"  Status: ERROR — invalid alternate base '{a}'");
                            sb.AppendLine();
                            continue;
                        }

                        if (genome[genomeIdx] != refByte)
                        {
                            var actualBase = NucleotideHelper.GetChar(genome[genomeIdx]);
                            sb.AppendLine($"  Status: WARNING — genome has '{actualBase}' at position {pos}, not '{r}'");
                        }

                        mutatedCodon[residueInCodon] = altByte;
                        var mutatedAa = TranslationTable.TranslateCodon(mutatedCodon);
                        var mutatedAaChar = mutatedAa < 23 ? AminoAcidHelper.GetChar(mutatedAa) : '?';

                        var mutType = ClassifyMutation(originalAa, mutatedAa, r, a);

                        var codonStr = NucleotideHelper.ToString(codon, record.Type);
                        var mutCodonStr = NucleotideHelper.ToString(mutatedCodon, record.Type);
                        var aaName = originalAa < 23 ? GetAaAbbreviation(originalAa) : "???";
                        var mutAaName = mutatedAa < 23 ? GetAaAbbreviation(mutatedAa) : "???";

                        var aaPos = codonIndex + 1;

                        sb.AppendLine($"  CDS: frame +{cf + 1}");
                        sb.AppendLine($"  Codon #{aaPos} (nt {codonStartInGenome + regionStart}-{codonStartInGenome + regionStart + 2})");
                        sb.AppendLine($"  Position in codon: base {residueInCodon + 1} of 3");
                        sb.AppendLine($"  Original: {codonStr} → {originalAaChar} ({aaName})");
                        sb.AppendLine($"  Mutated:  {mutCodonStr} → {mutatedAaChar} ({mutAaName})");
                        sb.AppendLine($"  Status: {mutType}");
                    }
                    else
                    {
                        var baseChar = NucleotideHelper.GetChar(genome[genomeIdx]);
                        sb.AppendLine($"  Base: {baseChar}");
                        sb.AppendLine($"  Status: NO_CDS — no coding region reference available");
                    }

                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static string ClassifyMutation(byte originalAa, byte mutatedAa, char refBase, char altBase)
    {
        if (originalAa == mutatedAa) return "SYNONYMOUS (silent)";
        if (mutatedAa == (byte)AminoAcid.Stop) return "NONSENSE (premature stop)";
        if (originalAa == (byte)AminoAcid.Stop) return "READTHROUGH (stop lost)";
        // Simple indel detection: if ref or alt length differs (doesn't apply for SNV)
        // For single base changes, it's missense if different aa
        return "MISSENSE";
    }

    private static string GetAaAbbreviation(byte aa)
    {
        return aa switch
        {
            (byte)AminoAcid.Ala => "Ala", (byte)AminoAcid.Arg => "Arg",
            (byte)AminoAcid.Asn => "Asn", (byte)AminoAcid.Asp => "Asp",
            (byte)AminoAcid.Cys => "Cys", (byte)AminoAcid.Gln => "Gln",
            (byte)AminoAcid.Glu => "Glu", (byte)AminoAcid.Gly => "Gly",
            (byte)AminoAcid.His => "His", (byte)AminoAcid.Ile => "Ile",
            (byte)AminoAcid.Leu => "Leu", (byte)AminoAcid.Lys => "Lys",
            (byte)AminoAcid.Met => "Met", (byte)AminoAcid.Phe => "Phe",
            (byte)AminoAcid.Pro => "Pro", (byte)AminoAcid.Ser => "Ser",
            (byte)AminoAcid.Thr => "Thr", (byte)AminoAcid.Trp => "Trp",
            (byte)AminoAcid.Tyr => "Tyr", (byte)AminoAcid.Val => "Val",
            (byte)AminoAcid.Stop => "Stop", (byte)AminoAcid.Gap => "Gap",
            _ => "X"
        };
    }
}
