namespace Sequentia.Core;

public static class LcpArray
{
    /// <summary>
    /// Build the LCP (Longest Common Prefix) array from a suffix array in O(n) using Kasai's algorithm.
    /// </summary>
    public static int[] Build<T>(ReadOnlySpan<T> data, ReadOnlySpan<int> sa)
        where T : IEquatable<T>
    {
        var n = data.Length;
        var lcp = new int[n];
        var inv = new int[n];
        for (var i = 0; i < n; i++) inv[sa[i]] = i;

        var h = 0;
        for (var i = 0; i < n; i++)
        {
            var pos = inv[i];
            if (pos == 0) { h = 0; continue; }
            var j = sa[pos - 1];
            while (i + h < n && j + h < n && data[i + h].Equals(data[j + h]))
                h++;
            lcp[pos] = h;
            if (h > 0) h--;
        }

        return lcp;
    }
}
