using System.Collections.Concurrent;

namespace Sequentia.Analysis;

public class PmiMatrix<T> where T : IEquatable<T>
{
    public Dictionary<(T, T), double> Entries { get; init; } = new();
    public int VocabularySize { get; init; }
    public int WindowSize { get; init; }

    public List<(T a, T b, double pmi)> TopPairs(int k = 50) =>
        Entries.OrderByDescending(e => e.Value).Take(k)
            .Select(e => (e.Key.Item1, e.Key.Item2, e.Value)).ToList();

    public List<(T a, T b, double pmi)> BottomPairs(int k = 50) =>
        Entries.OrderBy(e => e.Value).Take(k)
            .Select(e => (e.Key.Item1, e.Key.Item2, e.Value)).ToList();
}

public record ScalePreset(int MinGranularity, int MaxSpan, double StepFactor);

public class MultiScalePmi<T> where T : IEquatable<T>
{
    public Dictionary<int, PmiMatrix<T>> PerScale { get; init; } = new();
    public Dictionary<(T, T), double> Stability { get; init; } = new();

    public List<((T a, T b), double meanPmi, double stability)> CoreBindings(int topK = 50)
        => Stability.OrderByDescending(e => e.Value).Take(topK)
            .Select(e =>
            {
                var meanPmi = PerScale.Values.Average(m => m.Entries.GetValueOrDefault(e.Key, 0));
                return ((e.Key.Item1, e.Key.Item2), meanPmi, e.Value);
            }).ToList();
}

public static class PmiCalculator
{
    public static readonly ScalePreset MachineCode  = new(2, 256, 2.0);
    public static readonly ScalePreset NaturalText  = new(3, 1024, 2.5);
    public static readonly ScalePreset DnaSequence  = new(3, 16384, 3.0);
    public static readonly ScalePreset UnknownBytes = new(2, 512, 2.0);

    public static PmiMatrix<T> Compute<T>(ReadOnlySpan<T> data, int windowSize)
        where T : IEquatable<T>
    {
        var (cooc, singles, totalPairs) = CountCooccurrences(data, windowSize);
        return BuildPmi(cooc, singles, totalPairs, windowSize);
    }

    public static MultiScalePmi<T> ComputeMultiScale<T>(ReadOnlySpan<T> data, int[] windowSizes)
        where T : IEquatable<T>
    {
        var result = new MultiScalePmi<T>();
        foreach (var w in windowSizes)
            result.PerScale[w] = Compute(data, w);

        // Stability: 1 - coefficient of variation of PMI across scales
        foreach (var pair in result.PerScale.Values.SelectMany(m => m.Entries.Keys).Distinct())
        {
            var pmis = windowSizes.Select(w =>
                result.PerScale[w].Entries.GetValueOrDefault(pair, 0.0)).ToList();
            var mean = pmis.Average();
            var std = Math.Sqrt(pmis.Average(p => (p - mean) * (p - mean)));
            var cv = mean != 0 ? std / Math.Abs(mean) : 1.0;
            result.Stability[pair] = Math.Max(0, 1.0 - cv);
        }

        return result;
    }

    public static MultiScalePmi<T> ComputeAuto<T>(
        ReadOnlySpan<T> data,
        int minGranularity = 2, int maxSpan = 512, double stepFactor = 2.0)
        where T : IEquatable<T>
    {
        var sizes = new List<int>();
        var w = minGranularity;
        while (w <= maxSpan)
        {
            sizes.Add(w);
            w = (int)(w * stepFactor);
            if (w == sizes[^1]) break; // prevent infinite loop if stepFactor ≈ 1
        }
        return ComputeMultiScale(data, sizes.ToArray());
    }

    private static (Dictionary<(T, T), long> Cooc, Dictionary<T, long> Singles, long Total)
        CountCooccurrences<T>(ReadOnlySpan<T> data, int windowSize) where T : IEquatable<T>
    {
        var n = data.Length;
        var arr = data.ToArray(); // materialize for lambda capture (span is ref struct)

        var singles = new ConcurrentDictionary<T, long>();
        var cooc = new ConcurrentDictionary<(T, T), long>();
        long totalPairs = 0;

        Parallel.For(0, n, () => (LocalSingles: new Dictionary<T, long>(), LocalCooc: new Dictionary<(T, T), long>(), LocalTotal: 0L),
            (i, state, local) =>
            {
                var a = arr[i];
                local.LocalSingles.TryGetValue(a, out var sa);
                local.LocalSingles[a] = sa + 1;

                var end = Math.Min(i + windowSize, n);
                for (var j = i + 1; j < end; j++)
                {
                    var b = arr[j];
                    var key = (a, b);
                    local.LocalCooc.TryGetValue(key, out var c);
                    local.LocalCooc[key] = c + 1;
                    local.LocalTotal++;
                }
                return local;
            },
            local =>
            {
                foreach (var (k, v) in local.LocalSingles)
                    singles.AddOrUpdate(k, v, (_, old) => old + v);
                foreach (var (k, v) in local.LocalCooc)
                    cooc.AddOrUpdate(k, v, (_, old) => old + v);
                Interlocked.Add(ref totalPairs, local.LocalTotal);
            });

        return (new Dictionary<(T, T), long>(cooc), new Dictionary<T, long>(singles), totalPairs);
    }

    private static PmiMatrix<T> BuildPmi<T>(
        Dictionary<(T, T), long> cooc, Dictionary<T, long> singles,
        long totalPairs, int windowSize) where T : IEquatable<T>
    {
        var matrix = new PmiMatrix<T>
        {
            VocabularySize = singles.Count,
            WindowSize = windowSize
        };

        // Derive marginals from the co-occurrence matrix so joint and marginal
        // probabilities share one sample space (totalPairs). Previously pAb was
        // normalized by totalPairs while pA/pB were normalized by totalSingles
        // (raw token counts); that mismatch added a constant additive bias to every
        // PMI value and shifted the >0 association threshold.
        var margA = new Dictionary<T, long>();
        var margB = new Dictionary<T, long>();
        foreach (var ((a, b), count) in cooc)
        {
            margA[a] = margA.GetValueOrDefault(a) + count;
            margB[b] = margB.GetValueOrDefault(b) + count;
        }

        foreach (var ((a, b), count) in cooc)
        {
            var ma = margA[a];
            var mb = margB[b];
            // pmi = log2( p(a,b) / (p(a)·p(b)) ) = log2( count·N / (margA·margB) ), N = totalPairs
            var pmi = Math.Log2((double)count * totalPairs / (ma * mb));
            if (!double.IsNaN(pmi) && !double.IsInfinity(pmi))
                matrix.Entries[(a, b)] = pmi;
        }

        return matrix;
    }
}
