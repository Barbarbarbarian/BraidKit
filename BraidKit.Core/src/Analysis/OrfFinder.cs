using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

public enum StrandSearch { Forward, Reverse, Both }

public sealed record OrfOptions(
    int MinLengthBp = 100,
    bool RequireStop = false,
    StrandSearch Strands = StrandSearch.Both,
    GeneticCode? GeneticCode = null);

/// <summary>
/// One open reading frame, in absolute (forward-strand) 1-based genomic coordinates. Strand is
/// mandatory — coordinates alone are ambiguous without it.
/// </summary>
public sealed record Orf(
    int Start,       // 1-based, ≤ End
    int End,         // 1-based, inclusive
    char Strand,     // '+' or '-'
    int Frame,       // 1/2/3 (reading frame within the strand)
    int LengthBp,
    byte[] Protein,  // translated product (includes the stop residue when HasStop)
    bool HasStop);   // complete ORF (in-frame stop) vs runs off the end of the frame

/// <summary>
/// Single source of truth for open-reading-frame discovery. Scans both strands and returns
/// genome-coordinate ORFs in one call, so callers (CLI, MCP, the cds extractor) never have to
/// manage reverse complements or coordinate mapping themselves.
/// </summary>
public static class OrfFinder
{
    private const byte Met = (byte)AminoAcid.Met;
    private const byte Stop = (byte)AminoAcid.Stop;

    /// <summary>Find ORFs across the requested strands, sorted by length (longest first).</summary>
    public static List<Orf> FindAll(ReadOnlySpan<byte> seq, OrfOptions? options = null)
    {
        var opts = options ?? new OrfOptions();
        var results = new List<Orf>();
        var len = seq.Length;

        if (opts.Strands is StrandSearch.Forward or StrandSearch.Both)
            ScanStrand(seq, '+', len, opts, results);
        if (opts.Strands is StrandSearch.Reverse or StrandSearch.Both)
        {
            var rc = NucleotideHelper.GetReverseComplement(seq);
            ScanStrand(rc, '-', len, opts, results);
        }

        results.Sort((a, b) => b.LengthBp.CompareTo(a.LengthBp));
        return results;
    }

    private static void ScanStrand(ReadOnlySpan<byte> oriented, char strand, int origLen, OrfOptions opts, List<Orf> results)
    {
        for (var frame = 0; frame < 3; frame++)
        {
            var offset = frame;
            var codonCount = (oriented.Length - offset) / 3;
            var orfStartCodon = -1;
            var protein = new List<byte>();

            for (var c = 0; c < codonCount; c++)
            {
                // The genetic code governs BOTH stop-codon detection (which ORFs are found) AND
                // the translated protein, so it must thread into TranslateCodon here.
                var aa = TranslationTable.TranslateCodon(oriented.Slice(offset + c * 3, 3), opts.GeneticCode);

                // Accumulate the current ORF's amino acids as we walk.
                if (orfStartCodon != -1) protein.Add(aa);
                if (aa == Met && orfStartCodon == -1)
                {
                    orfStartCodon = c;
                    protein.Clear();
                    protein.Add(aa);
                }
                else if (aa == Stop && orfStartCodon != -1)
                {
                    AddIfLongEnough(results, strand, origLen, offset, orfStartCodon, c, hasStop: true, protein, opts);
                    orfStartCodon = -1;
                    protein.Clear();
                }
            }

            // Trailing ORF with no in-frame stop (runs to the end of the frame).
            if (orfStartCodon != -1 && !opts.RequireStop)
                AddIfLongEnough(results, strand, origLen, offset, orfStartCodon, codonCount - 1, hasStop: false, protein, opts);
        }
    }

    private static void AddIfLongEnough(
        List<Orf> results, char strand, int origLen, int offset,
        int startCodon, int endCodon, bool hasStop, List<byte> protein, OrfOptions opts)
    {
        var lengthBp = (endCodon - startCodon + 1) * 3;
        if (lengthBp < opts.MinLengthBp) return;

        var startNt = offset + startCodon * 3;   // 0-based inclusive, on the oriented strand
        var endNt = offset + endCodon * 3 + 2;   // 0-based inclusive

        // Forward: oriented index == genomic index. Reverse: RC index k -> genomic (origLen - k);
        // the start codon sits at the lower RC index (higher genomic coord), the stop at the
        // higher RC index (lower genomic coord), so report Start <= End.
        var (genomicStart, genomicEnd) = strand == '+'
            ? (startNt + 1, endNt + 1)
            : (origLen - endNt, origLen - startNt);

        results.Add(new Orf(genomicStart, genomicEnd, strand, offset + 1, lengthBp, protein.ToArray(), hasStop));
    }
}
