using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public static class MutationAnalyzer
{
    public static string Analyze(string filePath, int[] positions, char[] refs, char[] alts,
        int start = 0, int end = 0, bool cds = false, int table = 0)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        var forced = table > 0 ? GeneticCode.FromNcbiTable(table) : null;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end).ToList();
            if (records.Count == 0) return "Error: No sequences found.";

            var sb = new StringBuilder();
            sb.AppendLine("# Mutation Validation Report");
            sb.AppendLine($"  File: {Path.GetFileName(filePath)}");
            sb.AppendLine($"  Mutations: {positions.Length}");
            sb.AppendLine($"  CDS: {(cds ? "enabled" : "no")}");
            sb.AppendLine(new string('-', 60));
            sb.AppendLine();

            RunValidation(sb, records, positions, refs, alts, start > 0 ? start : 1, cds, forced);
            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    public static string AnalyzeByProtein(string filePath, string gene, string protein,
        int start = 0, int end = 0, bool cds = false, int table = 0)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        var forced = table > 0 ? GeneticCode.FromNcbiTable(table) : null;

        try
        {
            var records = SequenceReader.ReadRegion(filePath, start, end).ToList();
            if (records.Count == 0) return "Error: No sequences found.";

            var sb = new StringBuilder();
            sb.AppendLine("# Mutation Validation Report (by protein change)");
            sb.AppendLine($"  File: {Path.GetFileName(filePath)}");
            sb.AppendLine($"  Query: {gene} {protein}");
            sb.AppendLine($"  CDS: {(cds ? "enabled" : "no")}");
            sb.AppendLine(new string('-', 60));
            sb.AppendLine();

            if (!cds)
            {
                sb.AppendLine("  Error: --cds is required to resolve protein changes.");
                sb.AppendLine("  Usage: validate-mutation transcript.fasta --gene TP53 --protein R175H --cds");
                return sb.ToString();
            }

            foreach (var record in records)
            {
                if (record.Type is not (SequenceType.DNA or SequenceType.RNA))
                {
                    sb.AppendLine($"  [{record.Header}] Error: not a DNA/RNA sequence\n");
                    continue;
                }

                var genome = record.Sequence;
                var regionStart = start > 0 ? start : 1;
                var code = forced ?? record.GeneticCode;

                var cdsResult = SequenceReader.DetectCds(genome, code);
                if (cdsResult is null)
                {
                    sb.AppendLine($"  No CDS found (ORF >= 300bp). Cannot resolve protein change.\n");
                    continue;
                }

                var (cdsStart, cdsEnd, cdsFrame) = cdsResult.Value;

                // Parse "R175H" or "G12V"
                if (!TryParseProtein(protein, out var refAa, out var codonNum, out var altAa))
                {
                    sb.AppendLine($"  Error: invalid protein change '{protein}'. Use format like R175H, G12V\n");
                    continue;
                }

                // Translate CDS to protein
                // CDS span includes the terminal stop (DetectCds guarantees one); translate
                // everything but the stop so protSeq holds only real residues.
                var protSeq = TranslationTable.Translate(genome.AsSpan(cdsStart, cdsEnd - cdsStart + 1 - 3), code);

                if (codonNum < 1 || codonNum > protSeq.Length)
                {
                    sb.AppendLine($"  Error: codon {codonNum} out of range (1-{protSeq.Length})\n");
                    continue;
                }

                var actualAa = protSeq[codonNum - 1];
                if (actualAa != refAa)
                {
                    var actualChar = AminoAcidHelper.GetChar(actualAa);
                    sb.AppendLine($"  Warning: expected {AminoAcidHelper.GetChar(refAa)} at codon {codonNum}, found {actualChar}");
                }

                // Get the codon from genome
                var codonStart = cdsStart + (codonNum - 1) * 3;
                var codon = new byte[] { genome[codonStart], genome[codonStart + 1], genome[codonStart + 2] };

                // Find single-base change(s) that produce the target AA
                var changes = FindChanges(codon, altAa, code);
                if (changes.Count == 0)
                {
                    var c = AminoAcidHelper.GetChar;
                    sb.AppendLine($"  Error: no single-base change converts {c(refAa)}{codonNum}{c(altAa)} (requires multiple changes)\n");
                    continue;
                }

                // For now, take the first SNV
                var (posInCodon, refByte, altByte) = changes[0];
                var genomePos = codonStart + regionStart + posInCodon;
                var refChar = NucleotideHelper.GetChar(refByte);
                var altChar = NucleotideHelper.GetChar(altByte);

                sb.AppendLine($"  Resolved: {gene} {protein} → nt {genomePos} {refChar}>{altChar}");
                sb.AppendLine();

                RunValidation(sb, [record], [genomePos], [refChar], [altChar], regionStart, true, forced);
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    // ── Shared validation engine ──

    private static void RunValidation(StringBuilder sb, List<SequenceRecord> records,
        int[] positions, char[] refs, char[] alts, int regionStart, bool cds, GeneticCode? forcedCode = null)
    {
        foreach (var record in records)
        {
            var genome = record.Sequence;
            var code = forcedCode ?? record.GeneticCode;
            var header = record.Header ?? "seq";

            sb.AppendLine($"  Transcript: {header}");
            sb.AppendLine($"  Length: {genome.Length:N0} bp (region start: {regionStart})");

            (int cs, int ce, int cf)? cdsResult = null;
            if (cds)
            {
                cdsResult = SequenceReader.DetectCds(genome, code);
                if (cdsResult is not null)
                {
                    var (cs, ce, cf) = cdsResult.Value;
                    sb.AppendLine($"  CDS: frame +{cf + 1}, nt {cs + regionStart}-{ce + regionStart} ({(ce - cs + 1)}bp, {(ce - cs + 1) / 3 - 1}aa)");
                }
                else
                {
                    sb.AppendLine($"  CDS: none");
                }
            }

            sb.AppendLine();

            for (int m = 0; m < positions.Length; m++)
            {
                var pos = positions[m];
                var r = refs[m];
                var a = alts[m];

                var genomeIdx = pos - regionStart;
                sb.AppendLine($"  Mutation #{m + 1}: nt {pos:N0}  {r} → {a}");

                if (genomeIdx < 0 || genomeIdx >= genome.Length)
                {
                    sb.AppendLine($"  Status: ERROR — position {pos} out of range ({regionStart}-{regionStart + genome.Length - 1})");
                    sb.AppendLine();
                    continue;
                }

                if (cdsResult is null)
                {
                    var baseChar = NucleotideHelper.GetChar(genome[genomeIdx]);
                    sb.AppendLine($"  Base: {baseChar}");
                    sb.AppendLine($"  Status: NO_CDS");
                    sb.AppendLine();
                    continue;
                }

                var (cs, ce, cf) = cdsResult.Value;
                var absCdsStart = cs + regionStart;

                if (pos < absCdsStart || pos > ce + regionStart)
                {
                    sb.AppendLine($"  Status: NONCODING — outside CDS ({absCdsStart}-{ce + regionStart})");
                    sb.AppendLine();
                    continue;
                }

                var cdsPos = pos - absCdsStart;
                var codonIndex = cdsPos / 3;
                var residueInCodon = cdsPos % 3;
                var codonStartInGenome = cs + codonIndex * 3;

                if (codonStartInGenome + 2 >= genome.Length)
                {
                    sb.AppendLine($"  Status: ERROR — codon out of bounds");
                    sb.AppendLine();
                    continue;
                }

                var codon = new byte[] { genome[codonStartInGenome], genome[codonStartInGenome + 1], genome[codonStartInGenome + 2] };
                var originalAa = TranslationTable.TranslateCodon(codon, code);
                var originalAaChar = AminoAcidHelper.GetChar(originalAa);

                var mutatedCodon = new byte[3];
                Array.Copy(codon, mutatedCodon, 3);

                var refByte = NucleotideHelper.FromChar(r);
                var altByte = NucleotideHelper.FromChar(a);
                if (refByte == byte.MaxValue || altByte == byte.MaxValue)
                {
                    sb.AppendLine($"  Status: ERROR — invalid base '{r}' or '{a}'");
                    sb.AppendLine();
                    continue;
                }

                if (genome[genomeIdx] != refByte)
                {
                    var actual = NucleotideHelper.GetChar(genome[genomeIdx]);
                    sb.AppendLine($"  Status: WARNING — genome has '{actual}' at position {pos}, not '{r}'");
                }

                mutatedCodon[residueInCodon] = altByte;
                var mutatedAa = TranslationTable.TranslateCodon(mutatedCodon, code);
                var mutatedAaChar = AminoAcidHelper.GetChar(mutatedAa);

                var mutType = Classify(originalAa, mutatedAa);
                var codonStr = NucleotideHelper.ToString(codon, record.Type);
                var mutCodonStr = NucleotideHelper.ToString(mutatedCodon, record.Type);

                var aaPos = codonIndex + 1;
                sb.AppendLine($"  CDS: frame +{cf + 1}");
                sb.AppendLine($"  Codon #{aaPos} (nt {codonStartInGenome + regionStart}-{codonStartInGenome + regionStart + 2})");
                sb.AppendLine($"  Position in codon: base {residueInCodon + 1}/3");
                sb.AppendLine($"  Original: {codonStr} → {originalAaChar} ({Abbrev(originalAa)})");
                sb.AppendLine($"  Mutated:  {mutCodonStr} → {mutatedAaChar} ({Abbrev(mutatedAa)})");
                sb.AppendLine($"  Status: {mutType}");
                sb.AppendLine();
            }
        }
    }

    // ── Protein change helpers ──

    private static bool TryParseProtein(string s, out byte refAa, out int codonNum, out byte altAa)
    {
        refAa = 0; codonNum = 0; altAa = 0;
        if (string.IsNullOrEmpty(s) || s.Length < 3) return false;

        refAa = AminoAcidHelper.FromChar(s[0]);
        if (refAa == byte.MaxValue) return false;

        int numEnd = 1;
        while (numEnd < s.Length && char.IsDigit(s[numEnd])) numEnd++;
        if (numEnd == 1) return false;
        if (!int.TryParse(s.AsSpan(1, numEnd - 1), out codonNum)) return false;
        if (numEnd >= s.Length) return false;   // no alt residue (e.g. "A12")

        var altChar = s[numEnd];
        if (altChar == '=') { altAa = refAa; return true; }
        altAa = AminoAcidHelper.FromChar(altChar);
        return altAa != byte.MaxValue;
    }

    private static List<(int posInCodon, byte refBase, byte altBase)> FindChanges(byte[] codon, byte targetAa, GeneticCode? code)
    {
        var bases = new byte[] { 0, 1, 2, 3 };
        var results = new List<(int, byte, byte)>();

        for (int p = 0; p < 3; p++)
        {
            var original = codon[p];
            foreach (var alt in bases)
            {
                if (alt == original) continue;
                var test = new byte[] { codon[0], codon[1], codon[2] };
                test[p] = alt;
                if (TranslationTable.TranslateCodon(test, code) == targetAa)
                    results.Add((p, original, alt));
            }
        }

        return results;
    }

    private static string Classify(byte originalAa, byte mutatedAa)
    {
        if (originalAa == mutatedAa) return "SYNONYMOUS (silent)";
        if (mutatedAa == (byte)AminoAcid.Stop) return "NONSENSE (premature stop)";
        if (originalAa == (byte)AminoAcid.Stop) return "READTHROUGH (stop lost)";
        return "MISSENSE";
    }

    private static string Abbrev(byte aa) => aa switch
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
