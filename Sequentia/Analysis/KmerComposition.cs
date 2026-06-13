using System.Runtime.CompilerServices;

namespace Sequentia.Analysis;

/// <summary>
/// Alignment-free sequence distance via k-mer composition vectors.
///
/// Each sequence is reduced to its k-mer frequency distribution (a probability
/// vector over the observed k-mer space); the distance between two sequences is
/// a divergence between their distributions. Unlike NCD (compression distance),
/// composition distance is computed from per-position k-mer statistics and is far
/// more discriminative on moderately-diverged sequences, where NCD saturates.
///
/// Two well-established alignment-free phylogeny metrics are provided:
///  - <see cref="JensenShannon{T}"/>: Jensen-Shannon distance (symmetric, bounded
///    [0,1], no smoothing needed). Core of the FFP (Feature Frequency Profile) method.
///  - <see cref="Cosine{T}"/>: 1 − cosine similarity on the composition vectors.
///    Core of the CVTree method; length-invariant by construction.
///
/// <b>Intended for value-type symbols</b> (byte, char, int). k-mer keys are derived
/// via FNV-1a over each symbol's hash; for value types the hash is deterministic.
/// </summary>
public static class KmerComposition
{
    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>
    /// Build the normalized k-mer frequency distribution of a sequence.
    /// Returns hash(k-mer) → probability (sums to 1 over the observed k-mers).
    /// </summary>
    public static Dictionary<ulong, double> Profile<T>(ReadOnlySpan<T> data, int k)
        where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        var counts = new Dictionary<ulong, long>();
        var n = data.Length - k + 1;
        if (n <= 0) return new Dictionary<ulong, double>();

        // Sliding FNV-1a: recompute per window (O(n·k)); fine for the k=4..6, n≤1M range.
        for (var i = 0; i < n; i++)
        {
            var h = FnvOffset;
            for (var j = 0; j < k; j++)
            {
                h ^= (ulong)data[i + j]!.GetHashCode();
                h *= FnvPrime;
            }
            counts.TryGetValue(h, out var c);
            counts[h] = c + 1;
        }

        var total = (double)n;
        var profile = new Dictionary<ulong, double>(counts.Count);
        foreach (var (key, c) in counts)
            profile[key] = c / total;
        return profile;
    }

    /// <summary>
    /// Jensen-Shannon distance between two sequences (0 = identical composition,
    /// 1 = completely disjoint). Symmetric and bounded; no smoothing required.
    /// </summary>
    public static double JensenShannon<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b, int k = 5)
        where T : IEquatable<T>
    {
        var p = Profile(a, k);
        var q = Profile(b, k);
        return JensenShannon(p, q);
    }

    /// <summary>
    /// Cosine distance between two sequences (0 = identical composition,
    /// 1 = orthogonal k-mer sets). Scale-invariant, so insensitive to length.
    /// </summary>
    public static double Cosine<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b, int k = 5)
        where T : IEquatable<T>
    {
        var p = Profile(a, k);
        var q = Profile(b, k);
        return Cosine(p, q);
    }

    /// <summary>
    /// Pairwise distance matrix from k-mer composition, computed in parallel.
    /// <paramref name="metric"/> selects JensenShannon ("js", default) or Cosine ("cos").
    /// </summary>
    public static double[,] DistanceMatrix<T>(T[][] sequences, int k = 5, string metric = "js")
        where T : IEquatable<T>
    {
        var n = sequences.Length;
        var matrix = new double[n, n];
        if (n < 2) return matrix;

        // Pre-compute each profile once (the expensive part).
        var profiles = new Dictionary<ulong, double>[n];
        Parallel.For(0, n, i => profiles[i] = Profile<T>(sequences[i], k));

        var pairs = new (int I, int J)[n * (n - 1) / 2];
        var idx = 0;
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
                pairs[idx++] = (i, j);

        var useCos = metric.Equals("cos", StringComparison.OrdinalIgnoreCase);
        Parallel.ForEach(pairs, pair =>
        {
            var d = useCos
                ? Cosine(profiles[pair.I], profiles[pair.J])
                : JensenShannon(profiles[pair.I], profiles[pair.J]);
            matrix[pair.I, pair.J] = d;
            matrix[pair.J, pair.I] = d;
        });

        return matrix;
    }

    // ── Profile-space distance kernels (no re-profiling) ──

    /// <summary>Jensen-Shannon distance between two normalized profiles.</summary>
    public static double JensenShannon(Dictionary<ulong, double> p, Dictionary<ulong, double> q)
    {
        // Iterate the union of keys. M[i] = (p[i]+q[i])/2 > 0 whenever p[i]>0 or q[i]>0,
        // so no smoothing is needed and JS is always finite.
        var div = 0.0;
        foreach (var (key, pi) in p)
        {
            q.TryGetValue(key, out var qi);
            var m = (pi + qi) / 2;
            div += 0.5 * pi * Math.Log2(pi / m);
        }
        foreach (var (key, qi) in q)
        {
            if (p.TryGetValue(key, out var pi))
                continue; // already counted in the p-loop (pi>0, q contribution handled there)
            var m = qi / 2;
            div += 0.5 * qi * Math.Log2(qi / m);
        }
        // Clamp tiny floating-point negatives before sqrt.
        return Math.Sqrt(Math.Max(0, div));
    }

    /// <summary>Cosine distance between two normalized profiles.</summary>
    public static double Cosine(Dictionary<ulong, double> p, Dictionary<ulong, double> q)
    {
        // Iterate the smaller map, look up in the larger.
        var (small, large) = p.Count <= q.Count ? (p, q) : (q, p);
        var dot = 0.0;
        foreach (var (key, v) in small)
        {
            if (large.TryGetValue(key, out var w))
                dot += v * w;
        }

        var normP = Math.Sqrt(SumSquares(p));
        var normQ = Math.Sqrt(SumSquares(q));
        if (normP == 0 || normQ == 0) return 1.0;
        var sim = dot / (normP * normQ);
        return 1.0 - Math.Clamp(sim, -1.0, 1.0);
    }

    private static double SumSquares(Dictionary<ulong, double> profile)
    {
        var s = 0.0;
        foreach (var v in profile.Values) s += v * v;
        return s;
    }
}
