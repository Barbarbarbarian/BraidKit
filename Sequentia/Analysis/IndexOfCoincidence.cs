namespace Sequentia.Analysis;

public static class IndexOfCoincidence
{
    /// <summary>
    /// IC = Σ n_i(n_i - 1) / (N(N - 1))
    /// Random (uniform): ≈ 1/alphabetSize. Structured: higher.
    /// </summary>
    public static double Compute<T>(ReadOnlySpan<T> data)
        where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(data.Length, 2);

        var counts = new Dictionary<T, long>();
        for (var i = 0; i < data.Length; i++)
        {
            var key = data[i];
            counts.TryGetValue(key, out var c);
            counts[key] = c + 1;
        }

        var n = (long)data.Length;
        var sum = 0L;
        foreach (var c in counts.Values)
            sum += c * (c - 1);

        return (double)sum / (n * (n - 1));
    }
}
