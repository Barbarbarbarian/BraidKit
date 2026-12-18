namespace BraidKit.Core.Analysis;

/// <summary>A verified window pair in 0-based start coordinates (exact similarity, post-filter).</summary>
internal sealed record WindowPair(int PosA, int PosB, double Similarity);

/// <summary>
/// Seed-index engine for dot-plot's <c>pairs</c> mode (BK-10). The brute-force design enumerated
/// every window pair — O(n_w²) comparisons plus an O(n_w²) cell array — which overflows int and
/// takes 20+ minutes somewhere past ~440 kb (888 kb contig at w=60/s=10: 88,820 windows →
/// 7.9e9 cells). This engine never materializes the matrix:
///
/// <list type="bullet">
/// <item><b>Seed prefilter</b> (repeat-array's trick): index every unambiguous k-mer of B's
/// windows, then for each A window count seed hits per B window. Only pairs sharing ≥ t distinct
/// seeds get an exact identity computation. Work scales with actual similarity structure, not
/// n_w².</item>
/// <item><b>Exact verification</b>: reported similarities are full-window comparisons — the seed
/// filter only gates candidates, so values are exact; borderline pairs can be missed, reported
/// ones are never wrong.</item>
/// <item><b>Adaptive parameters</b>: k from <c>minSimilarity</c> (higher identity → longer,
/// sparser seeds), t from the expected random-collision rate so false candidates stay ≈ tens per
/// A window. A work-estimate guard rejects parameter/size combinations that would still be
/// quadratic-in-practice, with guidance instead of a hang.</item>
/// <item>Very frequent seeds (repetitive genome noise) are skipped, like BLAST's common-word
/// masking; ambiguous bases (anything beyond A/C/G/T) never seed.</item>
/// </list>
/// </summary>
internal static class WindowPairFinder
{
    /// <summary>Beyond this many verified pairs we stop and disclose partial output (pathological
    /// repetitive inputs would otherwise verify unbounded pairs).</summary>
    private const int MaxVerified = 400_000;

    private const double MaxIncrements = 6e9;   // seed-hit counting budget (~tens of seconds)
    private const double MaxFalsePerWindow = 80; // false candidates tolerated per A window

    public static List<WindowPair> Find(
        ReadOnlySpan<byte> seqA, ReadOnlySpan<byte> seqB, int window, int step,
        double minSimilarity, int topN, bool selfComparison,
        Func<int, int, bool>? exclude, out bool candidateCapped, Action<string>? progress = null)
    {
        candidateCapped = false;
        var nA = FullWindowCount(seqA.Length, window, step);
        var nB = FullWindowCount(seqB.Length, window, step);
        if (nA == 0 || nB == 0) return [];

        var k = PickSeedLength(minSimilarity);
        var l = window - k + 1;
        if (l < 1) throw BruteForceFallback(); // window smaller than any seed

        // ── work-estimate guard: refuse parameter/size combos that stay quadratic in practice ──
        var lambdaBg = 2.0 * l * l / Math.Pow(4, k); // ×2: base-composition skew safety margin
        var t = 1;
        while (t <= 4 && nB * PoissonTail(lambdaBg, t) > MaxFalsePerWindow) t++;
        var avgFreq = 2.0 * nB * l / Math.Pow(4, k);
        var increments = nA * (double)l * avgFreq;
        if (t > 4 || increments > MaxIncrements)
            throw new InvalidOperationException(
                $"--min-sim {minSimilarity:F2} with this sequence size needs too much work for the seed index " +
                "(similarity too low for seeds to discriminate). Raise --min-sim (>= 0.6 recommended), " +
                "increase --step, or narrow the region.");

        // ── sensitivity guard: if even a true minSimilarity-level pair barely shares seeds, the
        // engine would run blind and report nothing — fail fast with guidance instead ──
        var lambdaTrue = l * Math.Pow(minSimilarity, k);
        if (PoissonTail(lambdaTrue, t) < 0.2)
            throw new InvalidOperationException(
                $"--min-sim {minSimilarity:F2} is below what exact seeds can detect at this size " +
                "(no intact k-mers left between such diverged windows). Raise --min-sim, or narrow the input " +
                "to brute-force range (< ~4M window pairs, where low --min-sim is still supported).");

        progress?.Invoke($"dot-plot pairs: indexing {nB:N0} windows (k={k}, seed threshold {t})…");

        // ── build the B-side index: k-mer → window indices (deduped per window) ──
        var buckets = new List<int>[1 << (2 * k)];
        var windowKeys = new HashSet<uint>();
        for (var b = 0; b < nB; b++)
        {
            var start = b * step;
            windowKeys.Clear();
            for (var p = 0; p < l; p++)
                if (TryPack(seqB, start + p, k, out var key))
                    windowKeys.Add(key);
            foreach (var key in windowKeys)
                (buckets[key] ??= []).Add(b);
        }
        var freqCap = Math.Max(64, nB / 100); // very common seeds carry no discrimination

        progress?.Invoke($"dot-plot pairs: scanning {nA:N0} windows…");

        // ── scan A windows: count seed hits per B window, verify candidates exactly ──
        var counts = new int[nB];
        var touched = new List<int>();
        var verified = new List<WindowPair>();
        var verifiedCapReached = false;

        for (var a = 0; a < nA && !verifiedCapReached; a++)
        {
            var aStart = a * step;
            touched.Clear();
            windowKeys.Clear();
            for (var p = 0; p < l; p++)
            {
                if (!TryPack(seqA, aStart + p, k, out var key) || !windowKeys.Add(key)) continue;
                var hits = buckets[key];
                if (hits is null || hits.Count > freqCap) continue;
                foreach (var b in hits)
                    if (counts[b]++ == 0) touched.Add(b); // reset ledger: every touched window
            }

            foreach (var b in touched)
            {
                var seedHits = counts[b];
                counts[b] = 0; // reset now — sub-threshold counts must not leak into the next window
                if (seedHits < t) continue;
                if (selfComparison && b <= a) continue; // upper triangle only

                var bStart = b * step;
                if (selfComparison && Math.Abs(aStart - bStart) < window) continue; // diagonal band
                if (exclude?.Invoke(aStart, bStart) == true) continue;

                var sim = ExactSimilarity(seqA, aStart, seqB, bStart, window);
                if (sim >= minSimilarity)
                {
                    verified.Add(new WindowPair(aStart, bStart, sim));
                    if (verified.Count >= MaxVerified) { verifiedCapReached = true; break; }
                }
            }
        }

        candidateCapped = verifiedCapReached;
        return GreedySelect(verified, window, topN);
    }

    /// <summary>
    /// The pre-seed engine, kept as the fallback for very low similarity on small inputs (seeds
    /// cannot see ~0.3-identity pairs at any k — there are no exact k-mers left to seed with).
    /// Callers must keep the input small enough that n_w² is tractable.
    /// </summary>
    public static List<WindowPair> FindBrute(
        ReadOnlySpan<byte> seqA, ReadOnlySpan<byte> seqB, int window, int step,
        double minSimilarity, int topN, bool selfComparison,
        Func<int, int, bool>? exclude)
    {
        var nA = FullWindowCount(seqA.Length, window, step);
        var nB = FullWindowCount(seqB.Length, window, step);
        var verified = new List<WindowPair>();

        for (var a = 0; a < nA; a++)
        {
            var aStart = a * step;
            for (var b = 0; b < nB; b++)
            {
                if (selfComparison && b <= a) continue;
                var bStart = b * step;
                if (selfComparison && Math.Abs(aStart - bStart) < window) continue;
                if (exclude?.Invoke(aStart, bStart) == true) continue;

                var sim = ExactSimilarity(seqA, aStart, seqB, bStart, window);
                if (sim >= minSimilarity)
                    verified.Add(new WindowPair(aStart, bStart, sim));
            }
        }

        return GreedySelect(verified, window, topN);
    }

    /// <summary>
    /// Rank by similarity and greedily keep pairs whose window regions are unused on BOTH sides —
    /// each window region appears in at most one reported pair.
    /// </summary>
    private static List<WindowPair> GreedySelect(List<WindowPair> verified, int window, int topN)
    {
        if (verified.Count == 0) return [];

        verified.Sort((x, y) => y.Similarity.CompareTo(x.Similarity));
        var picked = new List<WindowPair>();
        var usedA = new List<(int Start, int End)>();
        var usedB = new List<(int Start, int End)>();

        foreach (var p in verified)
        {
            if (picked.Count >= topN) break;
            var spanA = (p.PosA, p.PosA + window - 1);
            var spanB = (p.PosB, p.PosB + window - 1);
            if (usedA.Any(u => Overlaps(u, spanA)) || usedB.Any(u => Overlaps(u, spanB))) continue;
            usedA.Add(spanA);
            usedB.Add(spanB);
            picked.Add(p);
        }
        return picked;
    }

    private static bool Overlaps((int Start, int End) a, (int Start, int End) b) =>
        a.Start <= b.End && b.Start <= a.End;

    /// <summary>Full windows only: starts 0, step, 2·step… ≤ length-window (truncated tail windows
    /// compare over a handful of bases — pure noise — and are excluded everywhere).</summary>
    private static int FullWindowCount(int length, int window, int step) =>
        length < window ? 0 : (length - window) / step + 1;

    internal static double ExactSimilarity(ReadOnlySpan<byte> a, int aStart, ReadOnlySpan<byte> b, int bStart, int window)
    {
        var matches = 0;
        for (var i = 0; i < window; i++)
            if (a[aStart + i] == b[bStart + i]) matches++;
        return (double)matches / window;
    }

    /// <summary>
    /// Seed length from the similarity floor: long enough that random windows stay discriminable,
    /// short enough that a true pair still shares seeds (expected shared ≈ (w−k+1)·minSim^k).
    /// </summary>
    private static int PickSeedLength(double minSimilarity) => minSimilarity switch
    {
        >= 0.80 => 10,
        >= 0.70 => 9,
        >= 0.60 => 8,
        _ => 7,
    };

    private static InvalidOperationException BruteForceFallback() =>
        new("--window is too small for the seed index at this --min-sim; raise --window (seeds must fit inside a window).");

    private static bool TryPack(ReadOnlySpan<byte> seq, int start, int k, out uint key)
    {
        uint v = 0;
        for (var i = 0; i < k; i++)
        {
            var b = seq[start + i];
            if (b > 3) { key = 0; return false; } // ambiguous (N/IUPAC) never seeds
            v = (v << 2) | b;
        }
        key = v;
        return true;
    }

    /// <summary>P(X ≥ t) for X ~ Poisson(λ).</summary>
    private static double PoissonTail(double lambda, int t)
    {
        var term = Math.Exp(-lambda);
        var sum = term;
        for (var i = 1; i < t; i++)
        {
            term *= lambda / i;
            sum += term;
        }
        return Math.Max(0, 1 - sum);
    }
}
