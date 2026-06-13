namespace Sequentia.Analysis;

public static class PermutationEntropy
{
    /// <summary>
    /// Bandt & Pompe (2002). Uses ordinal patterns, insensitive to absolute value bias.
    /// </summary>
    public static double Compute<T>(ReadOnlySpan<T> data, int order = 3)
        where T : IComparable<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(order, 2);
        var n = data.Length - order + 1;
        if (n <= 0) return 0;

        var patternCounts = new Dictionary<string, int>();
        var indices = new int[order];
        for (var i = 0; i < order; i++) indices[i] = i;

        for (var i = 0; i < n; i++)
        {
            // Sort indices by their corresponding values (bubble sort, stable by index for ties)
            for (var p = 0; p < order - 1; p++)
            {
                for (var q = p + 1; q < order; q++)
                {
                    var cmp = data[i + indices[p]].CompareTo(data[i + indices[q]]);
                    if (cmp > 0 || (cmp == 0 && indices[p] > indices[q]))
                        (indices[p], indices[q]) = (indices[q], indices[p]);
                }
            }

            var pattern = string.Join(",", indices);
            patternCounts.TryGetValue(pattern, out var c);
            patternCounts[pattern] = c + 1;
        }

        var total = (double)n;
        var entropy = 0.0;
        foreach (var count in patternCounts.Values)
        {
            var p = count / total;
            entropy -= p * Math.Log2(p);
        }

        // Normalize by maximum possible entropy (log2(order!))
        var maxEntropy = Math.Log2(Factorial(order));
        return maxEntropy > 0 ? entropy / maxEntropy : 0;
    }

    private static double Factorial(int n)
    {
        var result = 1.0;
        for (var i = 2; i <= n; i++) result *= i;
        return result;
    }
}
