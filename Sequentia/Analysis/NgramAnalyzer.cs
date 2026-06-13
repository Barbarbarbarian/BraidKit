namespace Sequentia.Analysis;

public class NgramProfile
{
    public double Entropy { get; init; }
    public double HapaxRatio { get; init; }
    public double Top10Concentration { get; init; }
    public double ZipfR2 { get; init; }
    public double ZipfAlpha { get; init; }
}

public record ConditionalEntropyCurve(int N, double H);

public static class NgramAnalyzer
{
    public static NgramProfile Analyze<T>(ReadOnlySpan<T> data, int n, CancellationToken ct = default)
        where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(data.Length, n);

        // Lazy verification: store array only when hash collision is possible (> 1 occurrence)
        var counts = new Dictionary<ulong, (T[]? Key, long Count)>();
        var totalNgrams = data.Length - n + 1;
        var buffer = new T[n];

        for (var i = 0; i < totalNgrams; i++)
        {
            ct.ThrowIfCancellationRequested();
            data.Slice(i, n).CopyTo(buffer);
            var hash = ComputeHash(buffer);

            if (counts.TryGetValue(hash, out var entry))
            {
                if (entry.Key is not null)
                {
                    if (entry.Key.AsSpan().SequenceEqual(buffer))
                    {
                        counts[hash] = (entry.Key, entry.Count + 1);
                    }
                    else
                    {
                        InsertWithCollision(counts, buffer, hash);
                    }
                }
                else
                {
                    // Second occurrence: need to store key for future verification
                    entry.Key = buffer.ToArray();
                    counts[hash] = (entry.Key, entry.Count + 1);
                }
            }
            else
            {
                // First occurrence: lazy — no array allocation
                counts[hash] = (null, 1);
            }
        }

        var vocabSize = counts.Count;
        var total = (double)totalNgrams;

        var entropy = 0.0;
        foreach (var (_, count) in counts.Values)
        {
            var p = count / total;
            entropy -= p * Math.Log2(p);
        }

        var hapaxCount = counts.Values.Count(v => v.Count == 1);
        var sortedCounts = counts.Values.Select(v => v.Count).OrderByDescending(c => c).ToList();
        var top10Sum = sortedCounts.Take(10).Sum();

        var pairs = sortedCounts
            .Select((count, rank) => (Log: Math.Log2(rank + 1), Freq: Math.Log2(count)))
            .ToList();

        var (alpha, r2) = FitPowerLaw(pairs);

        return new NgramProfile
        {
            Entropy = entropy,
            HapaxRatio = vocabSize > 0 ? (double)hapaxCount / vocabSize : 0,
            Top10Concentration = top10Sum / total,
            ZipfR2 = r2,
            ZipfAlpha = alpha
        };
    }

    public static ConditionalEntropyCurve[] ConditionalEntropyCurve<T>(
        ReadOnlySpan<T> data, int maxN = 8, CancellationToken ct = default)
        where T : IEquatable<T>
    {
        var results = new ConditionalEntropyCurve[maxN];
        double prevEntropy = 0;

        for (var n = 1; n <= maxN; n++)
        {
            ct.ThrowIfCancellationRequested();
            var profile = Analyze(data, n, ct);
            var condEntropy = n == 1 ? profile.Entropy : profile.Entropy - prevEntropy;
            results[n - 1] = new ConditionalEntropyCurve(n, Math.Abs(condEntropy));
            prevEntropy = profile.Entropy;
        }

        return results;
    }

    private static void InsertWithCollision<T>(Dictionary<ulong, (T[]? Key, long Count)> counts,
        T[] buffer, ulong hash) where T : IEquatable<T>
    {
        var alt = unchecked(hash + 1);
        while (counts.ContainsKey(alt))
        {
            if (counts[alt].Key?.AsSpan().SequenceEqual(buffer) == true)
            {
                var e = counts[alt];
                counts[alt] = (e.Key, e.Count + 1);
                return;
            }
            alt = unchecked(alt + 1);
        }
        counts[alt] = (buffer.ToArray(), 1);
    }

    private static ulong ComputeHash<T>(ReadOnlySpan<T> data) where T : IEquatable<T>
    {
        var hash = 14695981039346656037UL;
        foreach (var item in data)
        {
            hash ^= unchecked((ulong)item!.GetHashCode());
            hash *= 1099511628211UL;
        }
        return hash;
    }

    private static (double alpha, double r2) FitPowerLaw(List<(double LogRank, double LogFreq)> pairs)
    {
        if (pairs.Count < 3) return (0, 0);

        var n = pairs.Count;
        var sumX = 0.0;
        var sumY = 0.0;
        var sumXY = 0.0;
        var sumX2 = 0.0;
        var sumY2 = 0.0;

        foreach (var (x, y) in pairs)
        {
            sumX += x;
            sumY += y;
            sumXY += x * y;
            sumX2 += x * x;
            sumY2 += y * y;
        }

        var denom = n * sumX2 - sumX * sumX;
        if (denom == 0) return (0, 0);

        var slope = (n * sumXY - sumX * sumY) / denom;
        var intercept = (sumY - slope * sumX) / n;
        var meanY = sumY / n;

        var ssRes = 0.0;
        var ssTot = 0.0;
        foreach (var (x, y) in pairs)
        {
            var predicted = slope * x + intercept;
            ssRes += (y - predicted) * (y - predicted);
            ssTot += (y - meanY) * (y - meanY);
        }

        var r2 = ssTot > 0 ? 1 - ssRes / ssTot : 0;
        return (-slope, r2);
    }
}
