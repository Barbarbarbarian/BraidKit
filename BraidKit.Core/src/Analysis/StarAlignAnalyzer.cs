using System.Text;
using BraidKit.Core.Core;
using BraidKit.Core.IO;
using BraidKit.Core.Sequences;
using Sequentia.Core;

namespace BraidKit.Core.Analysis;

/// <summary>
/// Star-alignment conservation profile (BK-15): aligns every reference sequence globally
/// (Needleman-Wunsch, affine gaps, BLOSUM62) to a hub sequence, then reports per-hub-position
/// residue tallies — "which reference residues land on this column". This is the
/// cross-reference-invariant-site statistic (e.g. #30's "74/77 quadruplet-site prolines map to
/// invariant prolines") that pairwise tools cannot express, at a fraction of progressive-MSA cost:
/// n alignments of a few hundred residues each, seconds at n=183.
///
/// Deliberately NOT a progressive MSA: no guide tree, no profile-profile stage — column semantics
/// are defined by the hub, which is exactly what "project onto the query" statistics want.
/// </summary>
public static class StarAlignAnalyzer
{
    private const int MaxCells = 1 << 26; // NW stores 3 int matrices + pointers — cap like SmithWaterman

    public static string Analyze(string centerFile, string refsFile,
        int gapOpen = 0, int gapExtend = 0, int bottom = 20, bool full = false)
    {
        var err = ErrorResult.ValidateFile(centerFile);
        if (err is not null) return err;
        err = ErrorResult.ValidateFile(refsFile);
        if (err is not null) return err;

        try
        {
            var center = SequenceReader.Read(centerFile).FirstOrDefault();
            if (center is null) return $"No sequences found in center file: {centerFile}";
            if (center.Type != SequenceType.Protein)
                return "Error: msa is protein-only (BLOSUM62). Translate nucleotide input first (translate --table for the right code).";

            var refs = SequenceReader.Read(refsFile).Where(r => r.Type == SequenceType.Protein).ToList();
            if (refs.Count == 0)
                return $"No protein sequences found in references file: {refsFile}";
            refs.RemoveAll(r => r.Sequence.Length == 0);

            var matrix = ScoringMatrices.Blosum62();
            var gaps = new GapCost(gapOpen > 0 ? gapOpen : 11, gapExtend > 0 ? gapExtend : 1);

            // star alignment: every reference against the hub
            var columns = new char[refs.Count][];
            var identities = new double[refs.Count];
            for (var r = 0; r < refs.Count; r++)
            {
                var ops = NeedlemanWunsch.Align(center.Sequence, refs[r].Sequence, matrix, gaps);
                columns[r] = ProjectOntoHub(center.Sequence, refs[r].Sequence, ops, out var identity);
                identities[r] = identity;
            }

            var sb = new StringBuilder();
            sb.AppendLine("# Star conservation profile");
            sb.AppendLine($"  Center:      {center.Header ?? "center"} ({center.Length:N0} aa)");
            sb.AppendLine($"  References:  {refs.Count:N0}   Matrix: BLOSUM62 (gap {gaps.Open}+{gaps.Extend})");
            sb.AppendLine($"  Identity to center:  avg {identities.Average() * 100:F1}%  " +
                          $"min {identities.Min() * 100:F1}%  max {identities.Max() * 100:F1}%");

            var centerStr = AminoAcidHelper.ToString(center.Sequence);
            var tallies = new (Dictionary<char, int> Counts, char Consensus)[center.Length];
            var identityPerPos = new double[center.Length];
            var fullyConserved = 0;
            for (var p = 0; p < center.Length; p++)
            {
                var counts = new Dictionary<char, int>();
                var matches = 0;
                foreach (var col in columns)
                {
                    var c = col[p];
                    counts[c] = counts.GetValueOrDefault(c) + 1;
                    if (c == centerStr[p]) matches++;
                }
                tallies[p] = (counts, counts.Where(kv => kv.Key != '-').MaxBy(kv => kv.Value).Key);
                identityPerPos[p] = (double)matches / refs.Count;
                if (matches == refs.Count) fullyConserved++;
            }

            sb.AppendLine($"  Fully conserved (invariant) positions: {fullyConserved:N0}/{center.Length:N0} " +
                          $"({(double)fullyConserved / center.Length * 100:F1}%)");
            sb.AppendLine();

            // Conservation grouped by hub residue — the "74/77 prolines" statistic.
            sb.AppendLine("Conservation by center residue:");
            sb.AppendLine($"  {"AA",3}  {"positions",9}  {"avg_identity",12}  {"consensus=AA",16}");
            foreach (var g in Enumerable.Range(0, center.Length)
                         .GroupBy(p => centerStr[p]).OrderBy(g => g.Key))
            {
                var n = g.Count();
                var avg = g.Average(p => identityPerPos[p]);
                var consensusMatches = g.Count(p => tallies[p].Consensus == centerStr[p]);
                sb.AppendLine($"  {g.Key,3}  {n,9}  {avg * 100,11:F1}%  {consensusMatches}/{n} ({(double)consensusMatches / n * 100:F1}%)");
            }
            sb.AppendLine();

            var order = Enumerable.Range(0, center.Length)
                .OrderBy(p => identityPerPos[p]).ThenBy(p => p).ToList();

            if (full)
            {
                sb.AppendLine("All positions:");
                AppendPositionTable(sb, Enumerable.Range(0, center.Length), centerStr, tallies, identityPerPos);
            }
            else
            {
                sb.AppendLine($"Least conserved positions (bottom {Math.Min(bottom, center.Length)}):");
                AppendPositionTable(sb, order.Take(bottom), centerStr, tallies, identityPerPos);
            }

            sb.AppendLine();
            return sb.ToString();
        }
        catch (Exception ex)
        {
            return ErrorResult.FromException(ex);
        }
    }

    private static void AppendPositionTable(StringBuilder sb, IEnumerable<int> positions,
        string centerStr, (Dictionary<char, int> Counts, char Consensus)[] tallies,
        double[] identityPerPos)
    {
        sb.AppendLine($"  {"Pos",5}  {"Center",6}  {"Identity",9}  Counts");
        foreach (var p in positions)
        {
            var counts = string.Join(" ", tallies[p].Counts.OrderByDescending(kv => kv.Value)
                .Take(6).Select(kv => $"{kv.Key}:{kv.Value}"));
            sb.AppendLine($"  {p + 1,5}  {centerStr[p],6}  {identityPerPos[p] * 100,8:F1}%  {counts}");
        }
    }

    /// <summary>
    /// Walk alignment ops, building one residue (or '-') per hub position. GapA (reference-only
    /// insertion) lands in no hub column; GapB (hub-only residue) records '-'.
    /// Identity = matches / hub length.
    /// </summary>
    private static char[] ProjectOntoHub(byte[] hub, byte[] reference, AlignOp[] ops, out double identity)
    {
        var col = new char[hub.Length];
        var i = 0;
        var j = 0;
        var matches = 0;
        foreach (var op in ops)
        {
            switch (op)
            {
                case AlignOp.Pair:
                    col[i] = AminoAcidHelper.GetChar(reference[j]);
                    if (hub[i] == reference[j]) matches++;
                    i++; j++;
                    break;
                case AlignOp.GapB:
                    col[i] = '-';
                    i++;
                    break;
                case AlignOp.GapA:
                    j++;
                    break;
            }
        }
        identity = hub.Length > 0 ? (double)matches / hub.Length : 0;
        return col;
    }

    // ── global alignment core (public = test seam, repo convention) ──

    public static class NeedlemanWunsch
    {
        /// <summary>Gotoh affine global alignment. Returns the op walk from the hub's start.</summary>
        public static AlignOp[] Align(byte[] a, byte[] b, DenseByteMatrix matrix, GapCost gaps)
        {
            var m = a.Length;
            var n = b.Length;
            if ((long)(m + 1) * (n + 1) > MaxCells)
                throw new InvalidOperationException(
                    $"Alignment too large for traceback ({m + 1:N0}×{n + 1:N0} cells). Split the sequences or shorten.");

            var stride = n + 1;
            var mat = new int[(m + 1) * stride];
            var ix = new int[(m + 1) * stride]; // gap in B (consume A)
            var iy = new int[(m + 1) * stride]; // gap in A (consume B)
            var ptr = new byte[(m + 1) * stride]; // 0=from M, 1=from X, 2=from Y (which matrix won the cell)

            mat[0] = 0;
            ix[0] = int.MinValue / 4;
            iy[0] = int.MinValue / 4;
            for (var i = 1; i <= m; i++)
            {
                ix[i * stride] = -(gaps.Open + (i - 1) * gaps.Extend); // penalties are subtracted
                iy[i * stride] = int.MinValue / 4;
                mat[i * stride] = int.MinValue / 4;
                ptr[i * stride] = 1;
            }
            for (var j = 1; j <= n; j++)
            {
                iy[j] = -(gaps.Open + (j - 1) * gaps.Extend);
                ix[j] = int.MinValue / 4;
                mat[j] = int.MinValue / 4;
                ptr[j] = 2;
            }

            for (var i = 1; i <= m; i++)
            {
                for (var j = 1; j <= n; j++)
                {
                    var s = matrix.Score(a[i - 1], b[j - 1]);

                    var bestMat = Math.Max(mat[(i - 1) * stride + j - 1],
                                  Math.Max(ix[(i - 1) * stride + j - 1], iy[(i - 1) * stride + j - 1])) + s;

                    // X: consume a[i] against a gap in B — opened from M/Y, extended from X.
                    var openX = Math.Max(mat[(i - 1) * stride + j], iy[(i - 1) * stride + j]) - gaps.Open;
                    var bestX = Math.Max(openX, ix[(i - 1) * stride + j] - gaps.Extend);

                    // Y: consume b[j] against a gap in A.
                    var openY = Math.Max(mat[i * stride + j - 1], ix[i * stride + j - 1]) - gaps.Open;
                    var bestY = Math.Max(openY, iy[i * stride + j - 1] - gaps.Extend);

                    mat[i * stride + j] = bestMat;
                    ix[i * stride + j] = bestX;
                    iy[i * stride + j] = bestY;
                    ptr[i * stride + j] = (byte)(bestX >= bestMat && bestX >= bestY ? 1 : bestY > bestMat ? 2 : 0);
                }
            }

            // Traceback from the best of the three terminal cells.
            var state = ptr[m * stride + n];
            var ops = new List<AlignOp>(m + n);
            int ii = m, jj = n;
            while (ii > 0 || jj > 0)
            {
                if (state == 1 && ii > 0)
                {
                    ops.Add(AlignOp.GapB);
                    // ix here = ix_prev − extend (continue) or max(mat/iy prev) − open (open).
                    var prev = ix[ii * stride + jj] + gaps.Extend == ix[(ii - 1) * stride + jj]
                        ? (byte)1
                        : (byte)(mat[(ii - 1) * stride + jj] - gaps.Open == ix[ii * stride + jj] ? 0 : 2);
                    ii--;
                    state = prev;
                }
                else if (state == 2 && jj > 0)
                {
                    ops.Add(AlignOp.GapA);
                    var prev = iy[ii * stride + jj] + gaps.Extend == iy[ii * stride + jj - 1]
                        ? (byte)2
                        : (byte)(mat[ii * stride + jj - 1] - gaps.Open == iy[ii * stride + jj] ? 0 : 1);
                    jj--;
                    state = prev;
                }
                else if (ii > 0 && jj > 0)
                {
                    ops.Add(AlignOp.Pair);
                    state = ptr[(ii - 1) * stride + jj - 1];
                    ii--;
                    jj--;
                }
                else if (ii > 0)
                {
                    ops.Add(AlignOp.GapB);
                    ii--;
                    state = 1;
                }
                else
                {
                    ops.Add(AlignOp.GapA);
                    jj--;
                    state = 2;
                }
            }

            ops.Reverse();
            return ops.ToArray();
        }
    }
}
