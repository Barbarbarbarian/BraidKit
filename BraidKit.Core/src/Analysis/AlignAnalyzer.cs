using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

/// <summary>
/// Smith-Waterman optimal local alignment with graded substitution scoring (BLOSUM62 for
/// proteins). Complements <see cref="SequenceDiffAnalyzer"/>: exact anchors need long perfect
/// matches and degrade past ~90% divergence, while a scored alignment keeps accumulating
/// signal down to ~30% identity — the remote-homology regime (e.g. the two serine proteases
/// of Alberts Fig. 3-13: ~40% identity, same fold). Where BLAST answers "who in the database
/// is homologous", this answers "are THESE two homologous, residue by residue" — offline.
/// </summary>
public static class AlignAnalyzer
{
    private const int BlockWidth = 60;

    // Karlin-Altschul gapped statistical parameters for BLOSUM62 + gap cost 11+1
    // (empirical values, Altschul et al. 1997). Bit score / E-value are only reported
    // for that canonical combination — other matrices/gap costs have different constants.
    private const double LambdaBlosum62 = 0.267;
    private const double KBlosum62 = 0.041;

    public static string Analyze(
        string fileA, string? fileB = null,
        string matrix = "auto", int gapOpen = 0, int gapExtend = 0,
        int start = 0, int end = 0, int maxHsp = 1)
    {
        var err = ErrorResult.ValidateFile(fileA);
        if (err is not null) return err;

        try
        {
            var recordsA = SequenceReader.ReadRegion(fileA, start, end).ToList();
            if (recordsA.Count == 0) return "Error: No sequences in first file.";

            if (fileB is not null)
            {
                err = ErrorResult.ValidateFile(fileB);
                if (err is not null) return err;
            }

            var recordsB = fileB is not null
                ? SequenceReader.ReadRegion(fileB, start, end).ToList()
                : recordsA;

            var sb = new StringBuilder();

            var pairs = Math.Min(recordsA.Count, recordsB.Count);
            for (int p = 0; p < pairs; p++)
            {
                FormatPair(sb, recordsA[p], recordsB[p], matrix, gapOpen, gapExtend, maxHsp);
                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private sealed record ResolvedMatrix(DenseByteMatrix Matrix, GapCost Gaps, string Name, bool CanonicalStats);

    private static ResolvedMatrix ResolveMatrix(string matrixName, SequenceType type, int gapOpen, int gapExtend)
    {
        var name = matrixName.Trim().ToLowerInvariant();
        if (name is "" or "auto")
            name = type == SequenceType.Protein ? "blosum62" : "dna";

        switch (name)
        {
            case "blosum62":
                var open = gapOpen > 0 ? gapOpen : 11;
                var extend = gapExtend > 0 ? gapExtend : 1;
                return new ResolvedMatrix(ScoringMatrices.Blosum62(), new GapCost(open, extend),
                    "BLOSUM62", CanonicalStats: open == 11 && extend == 1);
            case "dna":
                open = gapOpen > 0 ? gapOpen : 5;
                extend = gapExtend > 0 ? gapExtend : 2;
                return new ResolvedMatrix(ScoringMatrices.DnaSimple(), new GapCost(open, extend),
                    "DNA (+5/-4)", CanonicalStats: false);
            default:
                throw new ArgumentException($"Unknown matrix '{matrixName}' (auto|blosum62|dna)");
        }
    }

    private static void FormatPair(
        StringBuilder sb, SequenceRecord recA, SequenceRecord recB,
        string matrixName, int gapOpen, int gapExtend, int maxHsp)
    {
        var seqA = recA.Sequence;
        var seqB = recB.Sequence;
        var resolved = ResolveMatrix(matrixName, recA.Type, gapOpen, gapExtend);

        // maxHsp > 1 switches to the domain-architecture view (Waterman-Eggert top-N
        // non-intersecting alignments); a noise floor of 10 keeps single-column HSPs out.
        var hsps = SmithWaterman.AlignMultiple<byte>(seqA, seqB, resolved.Matrix, resolved.Gaps,
            maxAlignments: maxHsp, minScore: maxHsp > 1 ? 10 : 1);
        var isProtein = recA.Type == SequenceType.Protein;

        sb.AppendLine($"# Pair (Smith-Waterman local alignment, {resolved.Name}, gap {resolved.Gaps.Open}+{resolved.Gaps.Extend})");
        sb.AppendLine($"  A: {recA.Header ?? "seq-A"} ({seqA.Length:N0})");
        sb.AppendLine($"  B: {recB.Header ?? "seq-B"} ({seqB.Length:N0})");
        sb.AppendLine();

        if (hsps.Count == 0)
        {
            sb.AppendLine("  No local alignment with positive score.");
            return;
        }

        for (var h = 0; h < hsps.Count; h++)
        {
            if (hsps.Count > 1)
                sb.AppendLine($"  HSP {h + 1}/{hsps.Count}");
            FormatScore(sb, hsps[h], resolved, seqA.Length, seqB.Length);
            sb.AppendLine();
            FormatAlignment(sb, seqA, seqB, resolved.Matrix, isProtein, hsps[h]);
            if (h + 1 < hsps.Count)
                sb.AppendLine();
        }
    }

    private static void FormatScore(
        StringBuilder sb, SmithWatermanResult result, ResolvedMatrix resolved, int lenA, int lenB)
    {
        sb.Append($"  Score: {result.Score}");
        if (resolved.CanonicalStats)
        {
            var bits = (LambdaBlosum62 * result.Score - Math.Log(KBlosum62)) / Math.Log(2);
            var e = (double)lenA * lenB * Math.Pow(2, -bits);
            sb.Append($"  (bits {bits:F1}, E {(e == 0 ? "< 1e-300" : e.ToString("G2"))})");
        }
        sb.AppendLine();
        sb.AppendLine($"  A range: {result.StartA + 1:N0} - {result.EndA + 1:N0}, B range: {result.StartB + 1:N0} - {result.EndB + 1:N0} (1-based)");
    }

    private static void FormatAlignment(
        StringBuilder sb, byte[] seqA, byte[] seqB, DenseByteMatrix matrix,
        bool isProtein, SmithWatermanResult result)
    {
        // Column statistics over the aligned block (BLAST conventions: denominator
        // includes gap columns; "positives" = columns with a positive matrix score).
        int identities = 0, positives = 0, gaps = 0;
        var ia = result.StartA; var ib = result.StartB;
        foreach (var op in result.Steps)
        {
            switch (op)
            {
                case AlignOp.Pair:
                    var s = matrix.Score(seqA[ia], seqB[ib]);
                    if (seqA[ia] == seqB[ib]) identities++;
                    if (s > 0) positives++;
                    ia++; ib++;
                    break;
                case AlignOp.GapB: gaps++; ia++; break;
                case AlignOp.GapA: gaps++; ib++; break;
            }
        }

        var columns = result.Steps.Count;
        sb.AppendLine($"  Identities = {identities:N0}/{columns:N0} ({100.0 * identities / columns:F1}%), " +
                      $"Positives = {positives:N0}/{columns:N0} ({100.0 * positives / columns:F1}%), " +
                      $"Gaps = {gaps:N0}/{columns:N0} ({100.0 * gaps / columns:F1}%)");
        sb.AppendLine();

        // BLAST-style blocks: Query / midline / Sbjct with 1-based coordinates per block.
        ia = result.StartA; ib = result.StartB;
        var pos = 0;
        while (pos < result.Steps.Count)
        {
            var end = Math.Min(pos + BlockWidth, result.Steps.Count);

            var qLine = new StringBuilder(end - pos);
            var midLine = new StringBuilder(end - pos);
            var sLine = new StringBuilder(end - pos);

            var qStart = ia + 1;
            var sStart = ib + 1;
            var qConsumed = false; var sConsumed = false;

            for (var k = pos; k < end; k++)
            {
                switch (result.Steps[k])
                {
                    case AlignOp.Pair:
                        var qc = ResidueChar(seqA[ia], isProtein);
                        var sc = ResidueChar(seqB[ib], isProtein);
                        qLine.Append(qc); sLine.Append(sc);
                        midLine.Append(qc == sc ? '|' : matrix.Score(seqA[ia], seqB[ib]) > 0 ? '+' : ' ');
                        ia++; ib++; qConsumed = true; sConsumed = true;
                        break;
                    case AlignOp.GapB:
                        qLine.Append(ResidueChar(seqA[ia], isProtein)); sLine.Append('-'); midLine.Append(' ');
                        ia++; qConsumed = true;
                        break;
                    case AlignOp.GapA:
                        qLine.Append('-'); sLine.Append(ResidueChar(seqB[ib], isProtein)); midLine.Append(' ');
                        ib++; sConsumed = true;
                        break;
                }
            }

            // When a block consumed nothing from one side (long gap), repeat that position.
            var qEnd = qConsumed ? ia : ia + 1;
            var sEnd = sConsumed ? ib : ib + 1;

            sb.AppendLine($"  Query  {qStart,6}  {qLine}  {qEnd}");
            sb.AppendLine($"           {"",6}  {midLine}");
            sb.AppendLine($"  Sbjct  {sStart,6}  {sLine}  {sEnd}");

            pos = end;
            if (pos < result.Steps.Count) sb.AppendLine();
        }
    }

    private static char ResidueChar(byte b, bool isProtein) =>
        isProtein ? AminoAcidHelper.GetChar(b) : NucleotideHelper.GetChar(b);
}
