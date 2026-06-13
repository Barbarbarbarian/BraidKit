using System.Buffers;

namespace Sequentia.Core;

public static class SuffixArray
{
    /// <summary>
    /// Build a suffix array for a byte sequence in O(n) using counting sort.
    /// </summary>
    public static int[] Build(ReadOnlySpan<byte> data)
    {
        var n = data.Length;
        if (n == 0) return [];

        var sa = new int[n];
        var rank = ArrayPool<int>.Shared.Rent(n);
        var newRank = ArrayPool<int>.Shared.Rent(n);
        try
        {
            // Initial sort by first byte (counting sort)
            Span<int> count = stackalloc int[256];
            count.Clear();
            for (var i = 0; i < n; i++) count[data[i]]++;
            for (var i = 1; i < 256; i++) count[i] += count[i - 1];
            for (var i = n - 1; i >= 0; i--) sa[--count[data[i]]] = i;

            // Initial ranking
            rank[sa[0]] = 0;
            var maxRank = 0;
            for (var i = 1; i < n; i++)
            {
                if (data[sa[i]] != data[sa[i - 1]]) maxRank++;
                rank[sa[i]] = maxRank;
            }

            PrefixDoubling(n, sa, rank, newRank, ref maxRank, null);
            return sa;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(rank);
            ArrayPool<int>.Shared.Return(newRank);
        }
    }

    /// <summary>
    /// Build a suffix array for any equatable type.
    /// Uses Dictionary-based initial grouping (O(n)), then prefix doubling
    /// with counting sort on integer ranks.
    /// </summary>
    public static int[] Build<T>(ReadOnlySpan<T> data)
        where T : IEquatable<T>
    {
        var n = data.Length;
        if (n == 0) return [];

        var sa = new int[n];
        var rank = ArrayPool<int>.Shared.Rent(n);
        var newRank = ArrayPool<int>.Shared.Rent(n);
        int[]? countArr = null;
        int[]? positionsArr = null;
        try
        {
            // Initial grouping: assign each distinct element (by Equals) a rank. When T
            // implements IComparable<T> the ranks follow the natural order; otherwise ranks
            // follow first-occurrence order (there is no defined element order to honor, so
            // any consistent total order yields a valid suffix array).
            var elementRanks = new Dictionary<T, int>(n);
            if (typeof(IComparable<T>).IsAssignableFrom(typeof(T)))
            {
                var uniques = new HashSet<T>(n);
                for (var i = 0; i < n; i++) uniques.Add(data[i]);
                var sorted = new List<T>(uniques);
                sorted.Sort();
                for (var i = 0; i < sorted.Count; i++)
                    elementRanks[sorted[i]] = i;
            }
            else
            {
                for (var i = 0; i < n; i++)
                    elementRanks.TryAdd(data[i], elementRanks.Count);
            }

            var maxRank = elementRanks.Count - 1;

            for (var i = 0; i < n; i++)
                rank[i] = elementRanks[data[i]];

            // Counting sort by initial rank
            var countSize = maxRank + 2;
            countArr = ArrayPool<int>.Shared.Rent(countSize);
            positionsArr = ArrayPool<int>.Shared.Rent(countSize);
            var count = countArr.AsSpan(0, countSize);
            var positions = positionsArr.AsSpan(0, countSize);
            count.Clear();

            for (var i = 0; i < n; i++) count[rank[i]]++;
            positions[0] = 0;
            for (var i = 1; i <= maxRank; i++)
                positions[i] = positions[i - 1] + count[i - 1];

            for (var i = 0; i < n; i++)
                sa[positions[rank[i]]++] = i;

            // Assign sorted ranks
            newRank[sa[0]] = 0;
            maxRank = 0;
            for (var i = 1; i < n; i++)
            {
                if (!data[sa[i]].Equals(data[sa[i - 1]])) maxRank++;
                newRank[sa[i]] = maxRank;
            }
            (rank, newRank) = (newRank, rank);

            PrefixDoubling(n, sa, rank, newRank, ref maxRank, null);
            return sa;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(rank);
            ArrayPool<int>.Shared.Return(newRank);
            if (countArr is not null) ArrayPool<int>.Shared.Return(countArr);
            if (positionsArr is not null) ArrayPool<int>.Shared.Return(positionsArr);
        }
    }

    private static void PrefixDoubling(int n, int[] sa, int[] rank, int[] newRank,
        ref int maxRank, System.IO.TextWriter? progress)
    {
        var tmpSa = ArrayPool<int>.Shared.Rent(n);
        int[]? countArr = null;
        var countLen = 0;
        try
        {
            for (var k = 1; k < n; k *= 2)
            {
                progress?.Write('.');

                var countSize = maxRank + 2;
                if (countLen < countSize)
                {
                    if (countArr is not null) ArrayPool<int>.Shared.Return(countArr);
                    countArr = ArrayPool<int>.Shared.Rent(countSize);
                    countLen = countSize;
                }
                var count = countArr.AsSpan(0, countSize);
                count.Clear();

                // Sort by second key: rank[i+k] + 1 (0 = no second key)
                for (var i = 0; i < n; i++)
                {
                    var key = sa[i] + k < n ? rank[sa[i] + k] + 1 : 0;
                    count[key]++;
                }
                for (var i = 1; i <= maxRank + 1; i++)
                    count[i] += count[i - 1];
                for (var i = n - 1; i >= 0; i--)
                {
                    var key = sa[i] + k < n ? rank[sa[i] + k] + 1 : 0;
                    tmpSa[--count[key]] = sa[i];
                }

                // Sort by first key: rank[i]
                count[..(maxRank + 1)].Clear();
                for (var i = 0; i < n; i++)
                    count[rank[tmpSa[i]]]++;
                for (var i = 1; i <= maxRank; i++)
                    count[i] += count[i - 1];
                for (var i = n - 1; i >= 0; i--)
                    sa[--count[rank[tmpSa[i]]]] = tmpSa[i];

                // Re-rank
                newRank[sa[0]] = 0;
                maxRank = 0;
                for (var i = 1; i < n; i++)
                {
                    var prev = sa[i - 1];
                    var cur = sa[i];
                    var r1 = rank[prev];
                    var r2 = rank[cur];
                    var r1k = prev + k < n ? rank[prev + k] : -1;
                    var r2k = cur + k < n ? rank[cur + k] : -1;
                    if (r1 != r2 || r1k != r2k) maxRank++;
                    newRank[cur] = maxRank;
                }
                (rank, newRank) = (newRank, rank);

                if (maxRank == n - 1) break;
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(tmpSa);
            if (countArr is not null) ArrayPool<int>.Shared.Return(countArr);
        }
    }
}
