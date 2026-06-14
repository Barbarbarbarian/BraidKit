namespace Sequentia.Core;

/// <summary>Segment kind in an anchor-based alignment.</summary>
public enum DiffType { Match, Replace, Insert, Delete }

/// <summary>
/// One aligned block of the anchor diff. For <see cref="DiffType.Insert"/>,
/// AStart==AEnd marks the insertion point in A; for <see cref="DiffType.Delete"/>,
/// BStart==BEnd marks the deletion point in B.
/// </summary>
public record DiffSegment(
    DiffType Type,
    long AStart, long AEnd,
    long BStart, long BEnd,
    int Length,
    int Mismatches,
    double Identity);

/// <summary>Result of an anchor-based diff between two sequences.</summary>
public record AnchorDiffResult(
    long ALength, long BLength,
    double OverallIdentity,   // matched / (matched + mismatched), excluding indels
    long AlignedLength,       // matched + mismatched (Match + Replace span)
    long IndelBytes,          // inserted + deleted
    int AnchorCount,
    List<DiffSegment> Segments);

/// <summary>
/// Anchor-based diff: finds exact-match anchors via rolling-hash, chains them with
/// a longest-increasing-subsequence pass, then classifies the gaps between anchors as
/// Match / Replace / Insert / Delete. Correctly handles indels, unlike the positional
/// <see cref="SequenceDiff"/>. Designed for both binary (patched builds, malware
/// variants) and biological (genome) comparison.
/// </summary>
public static class AnchorDiff
{
    // Polynomial rolling-hash base. A small prime keeps multiplications in fast scalar
    // range; correctness does not depend on it because every hit is byte-verified.
    private const ulong HashBase = 131UL;
    private const int MinEffectiveK = 4;

    /// <summary>
    /// Compare two sequences with indel-tolerant anchor alignment.
    /// <paramref name="minAnchorLength"/> is both the rolling-hash window size and the
    /// minimum anchor length (anchors shorter than this are discarded).
    /// </summary>
    public static AnchorDiffResult Compare<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b, int minAnchorLength = 16)
        where T : IEquatable<T>
    {
        if (minAnchorLength < 1)
            throw new ArgumentOutOfRangeException(nameof(minAnchorLength), "must be >= 1");

        // Both empty → vacuously identical.
        if (a.Length == 0 && b.Length == 0)
            return new AnchorDiffResult(0, 0, 1.0, 0, 0, 0, []);

        // No room for an anchor: treat the whole pair as one gap.
        if (a.Length < MinEffectiveK || b.Length < MinEffectiveK)
        {
            var gapSegs = ClassifyWholeGap(a, b);
            return BuildResult(a.Length, b.Length, chain: [], gapSegs);
        }

        var k = Math.Min(minAnchorLength, Math.Min(a.Length, b.Length));
        if (k < MinEffectiveK) k = MinEffectiveK;

        var anchors = FindAnchors(a, b, k);
        var chain = LongestChain(anchors);
        var segments = BuildSegments(chain, a, b);
        return BuildResult(a.Length, b.Length, chain, segments);
    }

    // ---------------- Step 1: rolling-hash seeds + greedy extension ----------------

    private readonly struct Anchor(int aStart, int aEnd, int bStart, int bEnd)
    {
        public readonly int AStart = aStart;
        public readonly int AEnd = aEnd;
        public readonly int BStart = bStart;
        public readonly int BEnd = bEnd;
        public int Length => AEnd - AStart + 1;
    }

    private static List<Anchor> FindAnchors<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b, int k)
        where T : IEquatable<T>
    {
        // Map elements to stable integer codes so the rolling hash works for any T.
        var (codesA, codesB) = Encode(a, b);

        // Rolling-hash index over B: hash → positions in B.
        // baseK = B^(k-1) is the weight of the outgoing byte in a polynomial hash
        // h = c[0]*B^(k-1) + c[1]*B^(k-2) + ... + c[k-1].
        var baseK = PowBase(k - 1);
        var bIndex = IndexB(codesB, k, baseK);

        var coveredA = new bool[a.Length];
        var anchors = new List<Anchor>();
        // B-side occupied intervals, kept sorted by start for overlap queries.
        // Required so that repeated content (e.g. duplicated code blocks, genome
        // repeats) does not anchor two A regions to the same B region — which would
        // otherwise be silently dropped by the LIS non-overlap check.
        var bOccupied = new List<(int Start, int End)>();

        ulong hash = InitialHash(codesA, k);
        int i = 0;
        while (i + k <= a.Length)
        {
            if (!coveredA[i] && bIndex.TryGetValue(hash, out var bPositions))
            {
                Anchor? chosen = null;
                foreach (var bPos in bPositions)
                {
                    if (!Verify(a, i, b, bPos, k)) continue;
                    var candidate = Extend(a, i, b, bPos, k);
                    // Prefer a B placement that does not collide with an already-used
                    // B interval; this is what lets us find every copy of a repeat.
                    if (!Overlaps(bOccupied, candidate.BStart, candidate.BEnd))
                    {
                        chosen = candidate;
                        break;
                    }
                    // Stash the first verified-but-colliding candidate as a fallback
                    // in case every candidate collides (degenerate input).
                    chosen ??= candidate;
                }

                if (chosen is { } anchor)
                {
                    for (var j = anchor.AStart; j <= anchor.AEnd; j++) coveredA[j] = true;
                    if (Overlaps(bOccupied, anchor.BStart, anchor.BEnd))
                    {
                        // Even the fallback collides on B — skip emitting it so the
                        // LIS chain stays clean; advance past it on the A side.
                        var next = anchor.AEnd + 1;
                        if (next + k <= a.Length)
                        {
                            i = next;
                            hash = InitialHash(codesA.AsSpan(next, k));
                            continue;
                        }
                        break;
                    }
                    anchors.Add(anchor);
                    InsertOccupied(bOccupied, anchor.BStart, anchor.BEnd);

                    var nextA = anchor.AEnd + 1;
                    if (nextA + k <= a.Length)
                    {
                        i = nextA;
                        hash = InitialHash(codesA.AsSpan(nextA, k));
                        continue;
                    }
                    break;
                }
            }

            // Slide the window by one.
            var prev = i;
            i++;
            if (i + k <= a.Length)
                hash = Roll(hash, codesA[prev], codesA[i + k - 1], baseK);
        }

        return anchors;
    }

    private static bool Overlaps(List<(int Start, int End)> intervals, int s, int e)
    {
        // Linear scan is fine: the interval count equals the anchor count, which is
        // small relative to the sequence. Sorted by start, so early-exit past `s`.
        foreach (var (start, end) in intervals)
        {
            if (start > e) return false;
            if (end >= s) return true;
        }
        return false;
    }

    private static void InsertOccupied(List<(int Start, int End)> intervals, int s, int e)
    {
        var idx = intervals.FindIndex(x => x.Start > s);
        if (idx < 0) intervals.Add((s, e));
        else intervals.Insert(idx, (s, e));
    }

    private static (int[] codesA, int[] codesB) Encode<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : IEquatable<T>
    {
        var map = new Dictionary<T, int>();
        var codesA = new int[a.Length];
        for (var i = 0; i < a.Length; i++)
        {
            if (!map.TryGetValue(a[i], out var c)) { c = map.Count; map[a[i]] = c; }
            codesA[i] = c;
        }
        var codesB = new int[b.Length];
        for (var i = 0; i < b.Length; i++)
        {
            if (!map.TryGetValue(b[i], out var c)) { c = map.Count; map[b[i]] = c; }
            codesB[i] = c;
        }
        return (codesA, codesB);
    }

    private static ulong PowBase(int k)
    {
        ulong p = 1UL;
        for (var i = 0; i < k; i++) p = unchecked(p * HashBase);
        return p;
    }

    private static ulong InitialHash(ReadOnlySpan<int> codes, int k)
    {
        ulong h = 0UL;
        for (var i = 0; i < k; i++) h = unchecked(h * HashBase + (ulong)codes[i]);
        return h;
    }

    private static ulong InitialHash(Span<int> codes)
    {
        ulong h = 0UL;
        for (var i = 0; i < codes.Length; i++) h = unchecked(h * HashBase + (ulong)codes[i]);
        return h;
    }

    // hash(i+1) = (hash(i) - out*baseK) * base + in
    private static ulong Roll(ulong hash, int outCode, int inCode, ulong baseK) =>
        unchecked((hash - unchecked((ulong)outCode * baseK)) * HashBase + (ulong)inCode);

    private static Dictionary<ulong, List<int>> IndexB(int[] codesB, int k, ulong baseK)
    {
        var idx = new Dictionary<ulong, List<int>>();
        if (codesB.Length < k) return idx;

        ulong h = 0UL;
        for (var i = 0; i < k; i++) h = unchecked(h * HashBase + (ulong)codesB[i]);
        AddIndex(idx, h, 0);

        for (var i = 1; i + k <= codesB.Length; i++)
        {
            h = Roll(h, codesB[i - 1], codesB[i + k - 1], baseK);
            AddIndex(idx, h, i);
        }
        return idx;
    }

    private static void AddIndex(Dictionary<ulong, List<int>> idx, ulong hash, int pos)
    {
        if (idx.TryGetValue(hash, out var list)) list.Add(pos);
        else idx[hash] = [pos];
    }

    private static bool Verify<T>(ReadOnlySpan<T> a, int aPos, ReadOnlySpan<T> b, int bPos, int k)
        where T : IEquatable<T>
    {
        for (var j = 0; j < k; j++)
            if (!a[aPos + j].Equals(b[bPos + j])) return false;
        return true;
    }

    private static Anchor Extend<T>(ReadOnlySpan<T> a, int aPos, ReadOnlySpan<T> b, int bPos, int k)
        where T : IEquatable<T>
    {
        var aStart = aPos;
        var bStart = bPos;
        var aEnd = aPos + k - 1;
        var bEnd = bPos + k - 1;

        // Grow right.
        while (aEnd + 1 < a.Length && bEnd + 1 < b.Length && a[aEnd + 1].Equals(b[bEnd + 1]))
        {
            aEnd++; bEnd++;
        }
        // Grow left.
        while (aStart - 1 >= 0 && bStart - 1 >= 0 && a[aStart - 1].Equals(b[bStart - 1]))
        {
            aStart--; bStart--;
        }
        return new Anchor(aStart, aEnd, bStart, bEnd);
    }

    // ---------------- Step 2: longest non-overlapping chain ----------------

    /// <summary>
    /// Longest chain of anchors that is strictly increasing in both A and B without
    /// overlap. O(n²) over the anchor count (anchors ≪ sequence length).
    /// </summary>
    private static List<Anchor> LongestChain(List<Anchor> anchors)
    {
        if (anchors.Count == 0) return [];

        var sorted = anchors.OrderBy(x => x.AStart).ThenBy(x => x.BStart).ToList();
        var n = sorted.Count;
        var dp = new int[n];
        var prev = new int[n];
        Array.Fill(dp, 1);
        Array.Fill(prev, -1);

        var bestEnd = 0;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < i; j++)
            {
                // Anchors must not overlap on either axis.
                if (sorted[j].AEnd < sorted[i].AStart && sorted[j].BEnd < sorted[i].BStart
                    && dp[j] + 1 > dp[i])
                {
                    dp[i] = dp[j] + 1;
                    prev[i] = j;
                }
            }
            if (dp[i] > dp[bestEnd]) bestEnd = i;
        }

        var chain = new List<Anchor>(dp[bestEnd]);
        for (var cur = bestEnd; cur != -1; cur = prev[cur]) chain.Add(sorted[cur]);
        chain.Reverse();
        return chain;
    }

    // ---------------- Step 3: gap classification ----------------

    private static List<DiffSegment> BuildSegments<T>(List<Anchor> chain, ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : IEquatable<T>
    {
        var segments = new List<DiffSegment>();
        if (chain.Count == 0)
            return ClassifyWholeGap(a, b);

        // Leading gap before the first anchor.
        ClassifyGap(segments, a, b,
            aStart: 0, aEnd: chain[0].AStart - 1,
            bStart: 0, bEnd: chain[0].BStart - 1,
            insPtA: -1, delPtB: -1);

        for (var i = 0; i < chain.Count; i++)
        {
            var anchor = chain[i];
            segments.Add(new DiffSegment(
                Type: DiffType.Match,
                AStart: anchor.AStart, AEnd: anchor.AEnd,
                BStart: anchor.BStart, BEnd: anchor.BEnd,
                Length: anchor.Length,
                Mismatches: 0,
                Identity: 1.0));

            if (i + 1 < chain.Count)
            {
                ClassifyGap(segments, a, b,
                    aStart: anchor.AEnd + 1, aEnd: chain[i + 1].AStart - 1,
                    bStart: anchor.BEnd + 1, bEnd: chain[i + 1].BStart - 1,
                    insPtA: anchor.AEnd, delPtB: anchor.BEnd);
            }
        }

        // Trailing gap after the last anchor.
        var last = chain[^1];
        ClassifyGap(segments, a, b,
            aStart: last.AEnd + 1, aEnd: a.Length - 1,
            bStart: last.BEnd + 1, bEnd: b.Length - 1,
            insPtA: last.AEnd, delPtB: last.BEnd);

        return segments;
    }

    /// <summary>
    /// Classify one inter-anchor gap. Empty sides mean "adjacent on that axis".
    /// Mixed-length gaps are split into a Replace (common prefix) + Insert/Delete tail.
    /// </summary>
    private static void ClassifyGap<T>(
        List<DiffSegment> segments, ReadOnlySpan<T> a, ReadOnlySpan<T> b,
        int aStart, int aEnd, int bStart, int bEnd,
        int insPtA, int delPtB)
        where T : IEquatable<T>
    {
        var aGap = aEnd - aStart + 1; // <= 0 when aStart > aEnd (empty)
        var bGap = bEnd - bStart + 1;
        var aEmpty = aStart > aEnd;
        var bEmpty = bStart > bEnd;
        if (aEmpty && bEmpty) return;

        if (aEmpty)
        {
            segments.Add(InsertSegment(insPtA, bStart, bEnd, bGap));
            return;
        }
        if (bEmpty)
        {
            segments.Add(DeleteSegment(aStart, aEnd, delPtB, aGap));
            return;
        }

        // Both sides non-empty: align the common-length prefix, emit the tail as indel.
        var common = Math.Min(aGap, bGap);
        if (common > 0)
        {
            var mism = CountMismatches(a, aStart, b, bStart, common);
            var identity = common == 0 ? 0.0 : (double)(common - mism) / common;
            segments.Add(new DiffSegment(
                Type: DiffType.Replace,
                AStart: aStart, AEnd: aStart + common - 1,
                BStart: bStart, BEnd: bStart + common - 1,
                Length: common,
                Mismatches: mism,
                Identity: identity));
        }

        var diff = Math.Abs(aGap - bGap);
        if (diff == 0) return;

        if (aGap > bGap)
        {
            // A tail is extra → Delete.
            var dStart = aStart + common;
            segments.Add(DeleteSegment(dStart, aEnd, delPtB < 0 ? bStart - 1 : delPtB, diff));
        }
        else
        {
            // B tail is extra → Insert.
            var iStart = bStart + common;
            segments.Add(InsertSegment(insPtA < 0 ? aStart - 1 : insPtA, iStart, bEnd, diff));
        }
    }

    private static int CountMismatches<T>(ReadOnlySpan<T> a, int aStart, ReadOnlySpan<T> b, int bStart, int len)
        where T : IEquatable<T>
    {
        var mism = 0;
        for (var i = 0; i < len; i++)
            if (!a[aStart + i].Equals(b[bStart + i])) mism++;
        return mism;
    }

    private static DiffSegment InsertSegment(int insPtA, int bStart, int bEnd, int length) => new(
        Type: DiffType.Insert,
        AStart: insPtA, AEnd: insPtA,
        BStart: bStart, BEnd: bEnd,
        Length: length,
        Mismatches: 0,
        Identity: 0.0);

    private static DiffSegment DeleteSegment(int aStart, int aEnd, int delPtB, int length) => new(
        Type: DiffType.Delete,
        AStart: aStart, AEnd: aEnd,
        BStart: delPtB, BEnd: delPtB,
        Length: length,
        Mismatches: 0,
        Identity: 0.0);

    /// <summary>When no anchors survive, treat the entire pair as one big gap.</summary>
    private static List<DiffSegment> ClassifyWholeGap<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : IEquatable<T>
    {
        var segments = new List<DiffSegment>();
        ClassifyGap(segments, a, b,
            aStart: 0, aEnd: a.Length - 1,
            bStart: 0, bEnd: b.Length - 1,
            insPtA: -1, delPtB: -1);
        return segments;
    }

    // ---------------- Result aggregation ----------------

    private static AnchorDiffResult BuildResult(int aLen, int bLen, List<Anchor> chain, List<DiffSegment> segments)
    {
        long matched = 0;      // fully matching aligned bases (Match spans + matching part of Replace)
        long aligned = 0;      // Match + Replace spans
        long indel = 0;        // Insert + Delete lengths

        foreach (var s in segments)
        {
            switch (s.Type)
            {
                case DiffType.Match:
                    matched += s.Length;
                    aligned += s.Length;
                    break;
                case DiffType.Replace:
                    matched += s.Length - s.Mismatches;
                    aligned += s.Length;
                    break;
                case DiffType.Insert:
                case DiffType.Delete:
                    indel += s.Length;
                    break;
            }
        }

        var identity = aligned == 0 ? 0.0 : (double)matched / aligned;
        return new AnchorDiffResult(
            ALength: aLen,
            BLength: bLen,
            OverallIdentity: identity,
            AlignedLength: aligned,
            IndelBytes: indel,
            AnchorCount: chain?.Count ?? 0,
            Segments: segments);
    }
}
