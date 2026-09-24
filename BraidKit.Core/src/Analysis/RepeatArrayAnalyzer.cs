using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

/// <summary>
/// Regularly-spaced repeat-array detection over sequence files — the biology layer on top
/// of Sequentia <see cref="RepeatArray"/> (the alphabet-generic core). Answers the
/// CRISPR/ART question: <i>are near-identical copies of a short repeat arranged at
/// near-constant spacing in this region?</i> — as opposed to <see cref="RepeatsAnalyzer"/>,
/// which reports which exact patterns recur at all. Algorithm provenance: Yoon et al. 2026
/// (ART pre-print) Methods; see <see cref="RepeatArray"/> for the pipeline.
/// <para>
/// Domain semantics added here: coding-repeat exclusion (GenBank input only — an array
/// whose spacings are all multiples of 3 and whose copies sit inside one annotated CDS is
/// set aside as likely coding periodicity, not an array) and reverse-complement palindromic
/// core detection on the consensus (stem-forming potential, the hallmark of CRISPR and ART
/// repeat cores). GenBank input reports genomic 1-based coordinates; other formats report
/// region-relative coordinates, matching the rest of the analyzer suite.
/// </para>
/// </summary>
public static class RepeatArrayAnalyzer
{
    private const int LargeInputThreshold = 100_000;
    private const int LargeInputShuffleCap = 20;
    private const int MinPalindromicCore = 6;

    public static string Analyze(
        string filePath,
        int minCopies = 3,
        int seedLen = 10,
        int mismatch = 1,
        int spacingMin = 60,
        int spacingMax = 600,
        int shuffles = 100,
        int start = 0,
        int end = 0)
    {
        var err = ErrorResult.ValidateFile(filePath);
        if (err is not null) return err;

        try
        {
            var sb = new StringBuilder();

            if (IsGenBankFile(filePath))
            {
                foreach (var gbr in GenBankReader.Read(filePath))
                {
                    if (gbr.Sequence.Length == 0)
                    {
                        sb.AppendLine($"# {gbr.Header}");
                        sb.AppendLine("No ORIGIN sequence in this record — skipped.");
                        sb.AppendLine();
                        continue;
                    }
                    var sliceStart = start > 0 ? start : 1;
                    var sliceEnd = end > 0 ? Math.Min(end, gbr.Sequence.Length) : gbr.Sequence.Length;
                    if (sliceStart >= sliceEnd)
                        return ErrorResult.Error($"Invalid region: start={start}, end={end}");

                    var record = gbr.ToSequenceRecord().Subsequence(sliceStart, sliceEnd);
                    AnalyzeRecord(sb, record, gbr.Features, sliceStart,
                        minCopies, seedLen, mismatch, spacingMin, spacingMax, shuffles);
                }
            }
            else
            {
                foreach (var record in SequenceReader.ReadRegion(filePath, start, end))
                    AnalyzeRecord(sb, record, null, 1,
                        minCopies, seedLen, mismatch, spacingMin, spacingMax, shuffles);
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static void AnalyzeRecord(
        StringBuilder sb, SequenceRecord record, List<GenBankFeature>? features, int coordinateBase,
        int minCopies, int seedLen, int mismatch, int spacingMin, int spacingMax, int shuffles)
    {
        var unit = record.Type == SequenceType.Protein ? "aa" : "nt";

        // The shuffle null multiplies cost by (1 + shuffles); the core targets a-few-KB
        // windows, so large records get a reduced default instead of a multi-minute run.
        var effectiveShuffles = shuffles;
        var shuffleNote = "";
        if (record.Length > LargeInputThreshold && shuffles > LargeInputShuffleCap)
        {
            effectiveShuffles = LargeInputShuffleCap;
            shuffleNote = $"\nNote: region > {LargeInputThreshold:N0} {unit} — shuffles reduced to {effectiveShuffles}; narrow --start/--end for full significance testing.";
        }

        var options = new RepeatArrayOptions(
            SeedLength: seedLen, MaxMismatch: mismatch, MinCopies: minCopies,
            SpacingMin: spacingMin, SpacingMax: spacingMax, ShuffleCount: effectiveShuffles);
        var results = RepeatArray.Find(record.Sequence, options);

        // Coding-repeat exclusion (GenBank only): mod-3 spacing + every copy inside one CDS.
        var codingExcluded = new List<(RepeatArrayResult Result, GenBankLocation Cds, string Gene)>();
        if (features is not null)
        {
            var cdsRanges = new List<(GenBankLocation Location, string Gene)>();
            foreach (var f in features)
            {
                if (f.Type != "CDS")
                    continue;
                if (GenBankLocationParser.TryParse(f.Location, out var loc))
                    cdsRanges.Add((loc, f.Gene ?? f.Product ?? ""));
            }

            for (var i = results.Count - 1; i >= 0; i--)
            {
                var r = results[i];
                if (!r.Spacings.All(s => s % 3 == 0))
                    continue;
                var blockLength = r.Consensus.Length;
                foreach (var (loc, gene) in cdsRanges)
                {
                    var allInside = r.Copies.All(c =>
                        loc.Start <= coordinateBase + c.Start &&
                        coordinateBase + c.Start + blockLength - 1 <= loc.End);
                    if (!allInside)
                        continue;
                    codingExcluded.Add((r, loc, gene));
                    results.RemoveAt(i);
                    break;
                }
            }
        }

        sb.AppendLine($"# {record.Header ?? record.Type.ToString()}");
        sb.Append($"Length: {record.Length:N0} {unit}  Params: seed={seedLen} mismatch={mismatch} min-copies={minCopies} spacing={spacingMin}-{spacingMax} shuffles={effectiveShuffles}");
        if (features is not null)
            sb.Append("  (coordinates: genomic)");
        sb.AppendLine();
        if (shuffleNote.Length > 0)
            sb.AppendLine(shuffleNote.TrimStart('\n'));
        sb.AppendLine();

        if (results.Count == 0 && codingExcluded.Count == 0)
        {
            sb.AppendLine($"No repeat arrays found (p <= {options.SignificanceMax}).");
            sb.AppendLine($"Structures with spacing < {spacingMin} {unit} are tandem repeats — see the `repeats` command.");
            sb.AppendLine();
            return;
        }

        for (var i = 0; i < results.Count; i++)
        {
            var r = results[i];
            sb.AppendLine($"Array {i + 1} — {r.Copies.Length} copies of a {r.Consensus.Length} {unit} repeat   chain score {r.ChainScore:F1}   p = {r.PValue:F4}");
            sb.AppendLine($"  Consensus: {Preview(r.Consensus, record.Type)}");

            if (record.Type is SequenceType.DNA or SequenceType.RNA)
            {
                var core = LongestPalindromicCore(r.Consensus);
                if (core is not null)
                    sb.AppendLine($"  Palindromic core: {Preview(core.Value.Slice, record.Type)} ({core.Value.Length} {unit}, stem-forming potential)");
            }

            if (r.Spacings.Length > 0)
            {
                var spacers = r.Spacings.Select(s => Math.Max(0, s - r.Consensus.Length)).ToArray();
                Array.Sort(spacers);
                var median = spacers[spacers.Length / 2];
                sb.AppendLine($"  Spacers: {spacers[0]}-{spacers[^1]} {unit} (median {median}); start-to-start spacing {r.Spacings.Min()}-{r.Spacings.Max()} {unit}");
            }

            sb.AppendLine($"    {"#",-4} {"Start",8}   {"Mism",-4}  Spacing");
            for (var c = 0; c < r.Copies.Length; c++)
            {
                var spacing = c == 0 ? "-" : r.Spacings[c - 1].ToString();
                sb.AppendLine($"    {c + 1,-4} {coordinateBase + r.Copies[c].Start,8}   {r.Copies[c].Mismatches,-4}  {spacing,7}");
            }
            sb.AppendLine();
        }

        for (var i = 0; i < codingExcluded.Count; i++)
        {
            var (r, cds, gene) = codingExcluded[i];
            var label = gene.Length > 0 ? gene : $"{cds.Start}-{cds.End}";
            sb.AppendLine($"Coding repeat (excluded) {i + 1} — {r.Copies.Length} copies of a {r.Consensus.Length} {unit} repeat inside CDS {label}");
            sb.AppendLine("  Spacings are multiples of 3 and every copy lies within one CDS — coding periodicity, not an array.");
            sb.AppendLine();
        }
    }

    /// <summary>
    /// Longest substring of the consensus that (nearly) equals its own reverse complement —
    /// exact self-complementarity within a mismatch tolerance of length/3, minimum
    /// <see cref="MinPalindromicCore"/> bases. Heuristic for stem-forming potential; real
    /// secondary-structure calls need an energy model (ViennaRNA), which stays out of scope.
    /// </summary>
    private static (byte[] Slice, int Length)? LongestPalindromicCore(byte[] consensus)
    {
        for (var len = consensus.Length; len >= MinPalindromicCore; len--)
        {
            for (var i = 0; i + len <= consensus.Length; i++)
            {
                var slice = consensus.AsSpan(i, len);
                var revComp = NucleotideHelper.GetReverseComplement(slice);
                var mismatches = 0;
                for (var j = 0; j < len; j++)
                    if (slice[j] != revComp[j])
                        mismatches++;
                if (mismatches <= len / 3)
                    return (slice.ToArray(), len);
            }
        }
        return null;
    }

    private static string Preview(byte[] bytes, SequenceType type) =>
        type == SequenceType.Protein
            ? AminoAcidHelper.ToString(bytes)
            : NucleotideHelper.ToString(bytes, type);

    private static bool IsGenBankFile(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext is ".gb" or ".gbk" or ".genbank";
    }
}
