using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Sequentia.Analysis;

public class EntropySegment
{
    public long Start { get; init; }
    public long End { get; init; }
    public double MeanEntropy { get; init; }
    public double StdDev { get; init; }
}

public static class SlidingEntropy
{
    public static (long offset, double entropy)[] Compute<T>(
        ReadOnlySpan<T> data, int windowSize, int step,
        Func<ReadOnlySpan<T>, double>? entropyCalculator = null)
        where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(step, 1);

        var calc = entropyCalculator ?? GetDefaultCalculator<T>();
        var resultCount = (data.Length - windowSize) / step + 1;
        if (resultCount <= 0) return [];

        var results = new (long offset, double entropy)[resultCount];
        for (var i = 0; i < resultCount; i++)
        {
            var start = (long)i * step;
            var window = data.Slice((int)start, Math.Min(windowSize, data.Length - (int)start));
            results[i] = (start, calc(window));
        }

        return results;
    }

    public static (long offset, double entropy)[] ComputeAuto<T>(
        ReadOnlySpan<T> data, int windowSize)
        where T : IEquatable<T>
        => Compute(data, windowSize, Math.Max(1, windowSize / 4));

    private static Func<ReadOnlySpan<T>, double> GetDefaultCalculator<T>() where T : IEquatable<T>
    {
        if (typeof(T) == typeof(byte))
        {
            return data =>
            {
                var bytes = MemoryMarshal.CreateReadOnlySpan(
                    ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(data)),
                    data.Length);
                return ByteEntropy(bytes);
            };
        }
        return GenericEntropy;
    }

    private static double ByteEntropy(ReadOnlySpan<byte> data)
    {
        Span<int> counts = stackalloc int[256];
        for (var i = 0; i < data.Length; i++) counts[data[i]]++;
        var entropy = 0.0;
        var n = (double)data.Length;
        for (var i = 0; i < 256; i++)
        {
            if (counts[i] > 0)
            {
                var p = counts[i] / n;
                entropy -= p * Math.Log2(p);
            }
        }
        return entropy;
    }

    private static double GenericEntropy<T>(ReadOnlySpan<T> data) where T : IEquatable<T>
    {
        var counts = new Dictionary<T, int>();
        for (var i = 0; i < data.Length; i++)
        {
            counts.TryGetValue(data[i], out var c);
            counts[data[i]] = c + 1;
        }
        var entropy = 0.0;
        var n = (double)data.Length;
        foreach (var count in counts.Values)
        {
            var p = count / n;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }
}

public static class EntropySegmentation
{
    public static List<EntropySegment> DetectBoundaries(
        (long offset, double entropy)[] curve,
        double sensitivity = 2.0,
        int minSegmentLength = 256)
    {
        if (curve.Length < 2) return [];

        // Compute first difference
        var diffs = new double[curve.Length - 1];
        var mean = 0.0;
        for (var i = 1; i < curve.Length; i++)
        {
            diffs[i - 1] = Math.Abs(curve[i].entropy - curve[i - 1].entropy);
            mean += diffs[i - 1];
        }
        mean /= diffs.Length;
        var std = Math.Sqrt(diffs.Average(d => (d - mean) * (d - mean)));

        var threshold = sensitivity * std;
        var boundaries = new List<long>();
        for (var i = 0; i < diffs.Length; i++)
        {
            if (diffs[i] > threshold)
                boundaries.Add(curve[i + 1].offset);
        }

        // Build segments
        var segments = new List<EntropySegment>();
        var segStart = curve[0].offset;
        foreach (var boundary in boundaries)
        {
            if (boundary - segStart >= minSegmentLength)
            {
                var segData = curve.Where(p => p.offset >= segStart && p.offset < boundary).ToList();
                if (segData.Count > 0)
                {
                    var segMean = segData.Average(p => p.entropy);
                    var segStd = Math.Sqrt(segData.Average(p => (p.entropy - segMean) * (p.entropy - segMean)));
                    segments.Add(new EntropySegment { Start = segStart, End = boundary, MeanEntropy = segMean, StdDev = segStd });
                }
                segStart = boundary;
            }
        }

        // Final segment
        var last = curve.Last().offset + 1;
        if (last - segStart >= minSegmentLength)
        {
            var segData = curve.Where(p => p.offset >= segStart).ToList();
            if (segData.Count > 0)
            {
                var segMean = segData.Average(p => p.entropy);
                var segStd = Math.Sqrt(segData.Average(p => (p.entropy - segMean) * (p.entropy - segMean)));
                segments.Add(new EntropySegment { Start = segStart, End = last, MeanEntropy = segMean, StdDev = segStd });
            }
        }

        return segments;
    }
}

public static class KsBoundaryDetector
{
    public static List<long> DetectBoundaries(
        ReadOnlySpan<double> signal, int windowSize, double alpha = 0.05, int step = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 4);
        if (step <= 0) step = windowSize / 4;

        var boundaries = new List<long>();
        var criticalValue = Math.Sqrt(-0.5 * Math.Log(alpha / 2));

        for (var i = windowSize; i < signal.Length - windowSize; i += step)
        {
            var left = signal.Slice(i - windowSize, windowSize);
            var right = signal.Slice(i, windowSize);

            // Two-sample KS statistic: max |F_left(x) - F_right(x)|
            // Simplified: compare sorted windows
            var leftSorted = new double[windowSize];
            var rightSorted = new double[windowSize];
            left.CopyTo(leftSorted);
            right.CopyTo(rightSorted);
            Array.Sort(leftSorted);
            Array.Sort(rightSorted);

            var d = 0.0;
            var li = 0;
            var ri = 0;
            while (li < windowSize && ri < windowSize)
            {
                var diff = Math.Abs((double)li / windowSize - (double)ri / windowSize);
                if (diff > d) d = diff;
                if (leftSorted[li] <= rightSorted[ri]) li++;
                else ri++;
            }

            var ks = d * Math.Sqrt(windowSize / 2.0);
            if (ks > criticalValue)
                boundaries.Add(i);
        }

        // Merge adjacent boundaries (within window/4 of each other)
        return MergeNearby(boundaries, Math.Max(1, windowSize / 4));
    }

    private static List<long> MergeNearby(List<long> boundaries, int minDistance)
    {
        if (boundaries.Count < 2) return boundaries;

        var merged = new List<long>();
        var groupStart = boundaries[0];
        var groupEnd = boundaries[0];

        for (var i = 1; i < boundaries.Count; i++)
        {
            if (boundaries[i] - groupEnd <= minDistance)
            {
                groupEnd = boundaries[i];
            }
            else
            {
                merged.Add((groupStart + groupEnd) / 2);
                groupStart = boundaries[i];
                groupEnd = boundaries[i];
            }
        }
        merged.Add((groupStart + groupEnd) / 2);
        return merged;
    }
}
