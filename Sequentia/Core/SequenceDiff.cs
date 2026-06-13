using System.Numerics;

namespace Sequentia.Core;

public record DiffRange(long Start, long End)
{
    public long Length => End - Start + 1;
}

public static class SequenceDiff
{
    /// <summary>
    /// Find positions where two spans differ, grouped into contiguous ranges.
    /// Only the common prefix (min length) is compared; if the spans differ in length,
    /// the trailing bytes of the longer span are reported as a single trailing range.
    /// </summary>
    public static List<DiffRange> FindDifferences<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : IEquatable<T>
    {
        var len = Math.Min(a.Length, b.Length);
        var diffs = new List<long>();
        for (var i = 0; i < len; i++)
        {
            if (!a[i].Equals(b[i]))
                diffs.Add(i);
        }
        var groups = GroupDiffs(diffs);
        AppendLengthTail(groups, a.Length, b.Length);
        return groups;
    }

    /// <summary>
    /// Find byte-level differences between two spans using SIMD acceleration.
    /// Compares 32 bytes at a time with Vector&lt;byte&gt;. If the spans differ in length,
    /// the trailing bytes of the longer span are reported as a single trailing range.
    /// </summary>
    public static List<DiffRange> FindDifferences(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var len = Math.Min(a.Length, b.Length);
        var diffs = new List<long>();
        var vecSize = Vector<byte>.Count;

        int i = 0;
        // SIMD: compare vectors of vecSize bytes
        for (; i + vecSize <= len; i += vecSize)
        {
            var va = new Vector<byte>(a.Slice(i, vecSize));
            var vb = new Vector<byte>(b.Slice(i, vecSize));
            if (Vector.EqualsAll(va, vb)) continue;

            // Vector differs — fall back to scalar within this chunk
            var end = i + vecSize;
            for (var j = i; j < end; j++)
            {
                if (a[j] != b[j])
                    diffs.Add(j);
            }
        }

        // Scalar tail
        for (; i < len; i++)
        {
            if (a[i] != b[i])
                diffs.Add(i);
        }

        var groups = GroupDiffs(diffs);
        AppendLengthTail(groups, a.Length, b.Length);
        return groups;
    }

    /// <summary>When the spans differ in length, append a range for the trailing bytes.</summary>
    private static void AppendLengthTail(List<DiffRange> groups, int aLen, int bLen)
    {
        if (aLen == bLen) return;
        groups.Add(new DiffRange(Math.Min(aLen, bLen), Math.Max(aLen, bLen) - 1));
    }

    private static List<DiffRange> GroupDiffs(List<long> diffs)
    {
        if (diffs.Count == 0) return [];

        var groups = new List<DiffRange>();
        var groupStart = diffs[0];
        var groupEnd = diffs[0];
        for (var i = 1; i < diffs.Count; i++)
        {
            if (diffs[i] == groupEnd + 1)
            {
                groupEnd = diffs[i];
            }
            else
            {
                groups.Add(new DiffRange(groupStart, groupEnd));
                groupStart = diffs[i];
                groupEnd = diffs[i];
            }
        }
        groups.Add(new DiffRange(groupStart, groupEnd));

        return groups;
    }
}
