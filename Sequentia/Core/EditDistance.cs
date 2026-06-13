using System.Buffers;

namespace Sequentia.Core;

public static class EditDistance
{
    private const int StackallocMax = 2048;

    /// <summary>
    /// Bounded Levenshtein distance with early termination.
    /// Returns maxDist + 1 if the distance exceeds the bound.
    /// Falls back to heap allocation for large inputs to avoid stack overflow.
    /// </summary>
    public static int Bounded<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b, int maxDist)
        where T : IEquatable<T>
    {
        var n = a.Length;
        var m = b.Length;
        if (Math.Abs(n - m) > maxDist) return maxDist + 1;
        if (n == 0) return m;
        if (m == 0) return n;

        var rentedPrev = m > StackallocMax ? ArrayPool<int>.Shared.Rent(m + 1) : null;
        var rentedCurr = m > StackallocMax ? ArrayPool<int>.Shared.Rent(m + 1) : null;
        Span<int> prev = rentedPrev is not null
            ? rentedPrev.AsSpan(0, m + 1)
            : stackalloc int[m + 1];
        Span<int> curr = rentedCurr is not null
            ? rentedCurr.AsSpan(0, m + 1)
            : stackalloc int[m + 1];

        try
        {
            for (var j = 0; j <= m; j++) prev[j] = j;

            for (var i = 1; i <= n; i++)
            {
                curr[0] = i;
                var rowMin = curr[0];
                for (var j = 1; j <= m; j++)
                {
                    var cost = a[i - 1].Equals(b[j - 1]) ? 0 : 1;
                    curr[j] = Math.Min(
                        Math.Min(prev[j] + 1, curr[j - 1] + 1),
                        prev[j - 1] + cost);
                    if (curr[j] < rowMin) rowMin = curr[j];
                }
                if (rowMin > maxDist) return maxDist == int.MaxValue ? int.MaxValue : maxDist + 1;
                var tmp = prev; prev = curr; curr = tmp;
            }
            return prev[m];
        }
        finally
        {
            if (rentedPrev is not null) ArrayPool<int>.Shared.Return(rentedPrev);
            if (rentedCurr is not null) ArrayPool<int>.Shared.Return(rentedCurr);
        }
    }

    /// <summary>
    /// Full Levenshtein distance (unbounded).
    /// </summary>
    public static int Levenshtein<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : IEquatable<T>
    {
        return Bounded(a, b, int.MaxValue);
    }
}
