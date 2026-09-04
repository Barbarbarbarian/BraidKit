namespace Sequentia.Core;

/// <summary>
/// One alignment step, walking the alignment from its start. <see cref="GapA"/> means
/// "B element aligned to a gap in A" (consumes one element of B); <see cref="GapB"/>
/// means "A element aligned to a gap in B" (consumes one element of A).
/// </summary>
public enum AlignOp : byte
{
    /// <summary>A[i] aligned to B[j] — match or mismatch, scored by the matrix.</summary>
    Pair = 0,
    /// <summary>Gap in A: B[j] aligned to '-'. Consumes one element of B.</summary>
    GapA = 1,
    /// <summary>Gap in B: A[i] aligned to '-'. Consumes one element of A.</summary>
    GapB = 2,
}

/// <summary>
/// Scoring function for one aligned element pair (e.g. BLOSUM62 for proteins, +5/-4 for
/// DNA, unit cost for binary). Injected so <see cref="SmithWaterman"/> stays alphabet-
/// agnostic — the same DP serves any token domain, only the matrix carries domain knowledge.
/// </summary>
public interface IScoringMatrix<T>
{
    int Score(T x, T y);
}

/// <summary>Adapts a delegate to <see cref="IScoringMatrix{T}"/> (unit-cost schemes, tests).</summary>
public sealed class DelegateMatrix<T>(Func<T, T, int> score) : IScoringMatrix<T>
{
    public int Score(T x, T y) => score(x, y);
}

/// <summary>
/// Dense 256x256 lookup matrix for byte alphabets, indexed as <c>(x &lt;&lt; 8) | y</c> —
/// works with any byte encoding (compact amino-acid codes, ASCII, raw binary values).
/// </summary>
public sealed class DenseByteMatrix : IScoringMatrix<byte>
{
    private readonly int[] _table;

    public DenseByteMatrix(int[] table256x256)
    {
        if (table256x256.Length != 256 * 256)
            throw new ArgumentException("table must have exactly 256*256 entries", nameof(table256x256));
        _table = table256x256;
    }

    /// <summary>
    /// Builds a symmetric matrix over the first <paramref name="alphabetSize"/> codes;
    /// every pair involving another code scores <paramref name="fallback"/>.
    /// </summary>
    public static DenseByteMatrix Symmetric(int alphabetSize, Func<int, int, int> score, int fallback)
    {
        var t = new int[256 * 256];
        Array.Fill(t, fallback);
        for (var x = 0; x < alphabetSize; x++)
            for (var y = 0; y < alphabetSize; y++)
                t[(x << 8) | y] = score(x, y);
        return new DenseByteMatrix(t);
    }

    public int Score(byte x, byte y) => _table[(x << 8) | y];
}

/// <summary>
/// Affine gap cost: a gap of length k costs <c>Open + k * Extend</c> (NCBI BLAST
/// convention — the classic protein setting is (11, 1), DNA (5, 2)). Charging Extend on
/// the first residue too keeps the cost linear in k with a single opening term.
/// </summary>
public readonly record struct GapCost(int Open, int Extend);

/// <summary>
/// Result of a Smith-Waterman local alignment. <see cref="StartA"/>/<see cref="StartB"/>
/// are 0-based offsets where the alignment begins; <see cref="Steps"/> walks forward from
/// there. Surface as 1-based coordinates at the presentation layer (BraidKit CLI/MCP
/// convention). When <see cref="Score"/> is 0 no local alignment was found and
/// <see cref="Steps"/> is empty.
/// </summary>
public sealed record SmithWatermanResult(
    int Score,
    int StartA,
    int StartB,
    int ConsumedA,
    int ConsumedB,
    IReadOnlyList<AlignOp> Steps)
{
    /// <summary>0-based inclusive end offset in A (−1 when no alignment).</summary>
    public int EndA => StartA + ConsumedA - 1;
    /// <summary>0-based inclusive end offset in B (−1 when no alignment).</summary>
    public int EndB => StartB + ConsumedB - 1;
}

/// <summary>
/// Smith-Waterman optimal LOCAL alignment with affine (Gotoh) gaps.
///
/// Unlike the exact-anchor chaining of <see cref="AnchorDiff"/> (which needs long perfect
/// matches), every aligned column contributes a graded score — mismatches inside conserved
/// regions still accumulate signal if the matrix rates them plausible. That is what makes
/// this the right tool for distant homologs (~30-90% identity) where anchors fail, and
/// why only the injected <see cref="IScoringMatrix{T}"/> carries domain knowledge.
///
/// The local semantics come from clamping every state at zero: regions whose best score
/// dips below zero are dropped, so the reported alignment covers only the segment pair
/// with maximal accumulated score (a single HSP). Score-only mode skips the traceback
/// pointer matrix (O(n·m) bytes) and keeps only rolling rows.
/// </summary>
public static class SmithWaterman
{
    /// <summary>
    /// Traceback needs one pointer byte per cell. 2^27 cells = 128 MiB — beyond this,
    /// pass <c>scoreOnly: true</c> (proteins are ~10^2-10^3 residues; whole genomes
    /// should go through anchors/seeding first).
    /// </summary>
    public const long MaxTracebackCells = 1L << 27;

    // Traceback pointer byte layout: bits 0-1 = state achieving the cell max, bit 2 = Ix
    // extended (rather than opened) at this cell, bit 3 = same for Iy.
    private const byte StateZero = 0;
    private const byte StatePair = 1;
    private const byte StateGapB = 2;
    private const byte StateGapA = 3;
    private const byte StateMask = 3;
    private const byte FlagGapBExtend = 4;
    private const byte FlagGapAExtend = 8;
    private const int NegInf = int.MinValue / 4;

    /// <summary>
    /// Optimal local alignment of <paramref name="a"/> and <paramref name="b"/> under
    /// <paramref name="matrix"/> and affine <paramref name="gap"/>. A k-length gap costs
    /// <c>gap.Open + k * gap.Extend</c>.
    /// </summary>
    /// <param name="scoreOnly">Skip traceback: compute only the optimal score (O(min(m,n))
    /// working memory). Result positions and steps are left empty.</param>
    public static SmithWatermanResult Align<T>(
        ReadOnlySpan<T> a, ReadOnlySpan<T> b,
        IScoringMatrix<T> matrix, GapCost gap,
        bool scoreOnly = false)
        where T : IEquatable<T>
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (gap.Open < 0 || gap.Extend < 0)
            throw new ArgumentOutOfRangeException(nameof(gap), "gap penalties must be >= 0");

        var n = a.Length;
        var m = b.Length;
        if (n == 0 || m == 0)
            return new SmithWatermanResult(0, 0, 0, 0, 0, []);

        if (!scoreOnly && (long)n * m > MaxTracebackCells)
            throw new InvalidOperationException(
                $"n*m = {(long)n * m:N0} cells exceeds the traceback budget ({MaxTracebackCells:N0}). " +
                "Use scoreOnly: true, or pre-seed with AnchorDiff and align windows.");

        var openExt = gap.Open + gap.Extend;

        // Rolling rows: previous (suffix 0) and current (suffix 1) per state.
        var hPrev = new int[m + 1]; var hCur = new int[m + 1];
        var mPrev = new int[m + 1]; var mCur = new int[m + 1];
        var xPrev = new int[m + 1]; var xCur = new int[m + 1]; // GapB state (consume a)
        var yPrev = new int[m + 1]; var yCur = new int[m + 1]; // GapA state (consume b)

        // Row 0: no alignment possible; H = 0 everywhere (local start boundary).
        for (var j = 0; j <= m; j++)
        {
            hPrev[j] = 0;
            mPrev[j] = NegInf; xPrev[j] = NegInf; yPrev[j] = NegInf;
        }

        var ptr = scoreOnly ? null : new byte[n * m];

        var best = 0;
        var bestI = 0; var bestJ = 0; var bestState = StateZero;

        for (var i = 1; i <= n; i++)
        {
            hCur[0] = 0;
            mCur[0] = NegInf; xCur[0] = NegInf; yCur[0] = NegInf;

            var diagH = hPrev[0]; // H(i-1, j-1), seeded with column 0
            var rowBase = (i - 1) * m;
            var ai = a[i - 1];

            for (var j = 1; j <= m; j++)
            {
                // Pair state: best prefix (any state) + this pair.
                var mVal = diagH + matrix.Score(ai, b[j - 1]);

                // GapB: open from Pair(i-1, j), extend from GapB(i-1, j).
                var xOpen = mPrev[j] - openExt;
                var xExt = xPrev[j] - gap.Extend;
                var xVal = xOpen; var xFlag = 0;
                if (xExt > xOpen) { xVal = xExt; xFlag = FlagGapBExtend; }
                if (xVal < 0) { xVal = 0; xFlag = 0; }

                // GapA: open from Pair(i, j-1), extend from GapA(i, j-1).
                var yOpen = mCur[j - 1] - openExt;
                var yExt = yCur[j - 1] - gap.Extend;
                var yVal = yOpen; var yFlag = 0;
                if (yExt > yOpen) { yVal = yExt; yFlag = FlagGapAExtend; }
                if (yVal < 0) { yVal = 0; yFlag = 0; }

                // Local alignment boundary: never let the score go below zero.
                var hVal = mVal; var state = StatePair;
                if (xVal > hVal) { hVal = xVal; state = StateGapB; }
                if (yVal > hVal) { hVal = yVal; state = StateGapA; }
                if (hVal <= 0) { hVal = 0; state = StateZero; }

                mCur[j] = mVal; xCur[j] = xVal; yCur[j] = yVal; hCur[j] = hVal;
                if (ptr is not null) ptr[rowBase + j - 1] = (byte)(state | xFlag | yFlag);

                if (hVal > best)
                {
                    best = hVal;
                    bestI = i; bestJ = j; bestState = state;
                }

                diagH = hPrev[j];
            }

            (hPrev, hCur) = (hCur, hPrev);
            (mPrev, mCur) = (mCur, mPrev);
            (xPrev, xCur) = (xCur, xPrev);
            (yPrev, yCur) = (yCur, yPrev);
        }

        if (best == 0 || scoreOnly || ptr is null)
            return new SmithWatermanResult(best, 0, 0, 0, 0, []);

        // Traceback from the global maximum back to a zero cell (the alignment start).
        // Steps are emitted back-to-front, then reversed.
        var steps = new List<AlignOp>();
        var ti = bestI; var tj = bestJ; var st = bestState;
        while (st != StateZero && ti >= 1 && tj >= 1)
        {
            var idx = (ti - 1) * m + (tj - 1);
            switch (st)
            {
                case StatePair:
                    steps.Add(AlignOp.Pair);
                    ti--; tj--;
                    st = (ti >= 1 && tj >= 1) ? (byte)(ptr[idx - m - 1] & StateMask) : StateZero;
                    break;

                case StateGapB:
                    steps.Add(AlignOp.GapB);
                    var keepGapB = (ptr[idx] & FlagGapBExtend) != 0;
                    ti--;
                    st = keepGapB ? StateGapB : StatePair;
                    break;

                case StateGapA:
                    steps.Add(AlignOp.GapA);
                    var keepGapA = (ptr[idx] & FlagGapAExtend) != 0;
                    tj--;
                    st = keepGapA ? StateGapA : StatePair;
                    break;
            }
        }
        steps.Reverse();

        var consumedA = 0; var consumedB = 0;
        foreach (var op in steps)
        {
            if (op != AlignOp.GapA) consumedA++;
            if (op != AlignOp.GapB) consumedB++;
        }

        return new SmithWatermanResult(best, bestI - consumedA, bestJ - consumedB, consumedA, consumedB, steps);
    }
}
