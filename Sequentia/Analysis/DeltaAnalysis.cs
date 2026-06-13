namespace Sequentia.Analysis;

public class DeltaProfile
{
    public double MeanDelta { get; init; }
    public double StdDevDelta { get; init; }
    public double SmallDeltaRatio { get; init; }
    public int[] DeltaHistogram { get; init; } = [];
}

public static class DeltaAnalysis
{
    public static DeltaProfile Analyze(ReadOnlySpan<byte> data, int elementSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elementSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(elementSize, 8,
            "Element size must be ≤ 8 (64-bit long).");
        var elementCount = data.Length / elementSize;
        if (elementCount < 2)
            return new DeltaProfile
            {
                MeanDelta = 0,
                StdDevDelta = 0,
                SmallDeltaRatio = 0,
                DeltaHistogram = new int[256]
            };

        var deltas = new List<long>(elementCount - 1);
        for (var i = 1; i < elementCount; i++)
        {
            var prev = ReadElement(data, (i - 1) * elementSize, elementSize);
            var cur = ReadElement(data, i * elementSize, elementSize);
            deltas.Add(AbsDiff(cur, prev));
        }

        var mean = deltas.Average();
        var variance = deltas.Average(d => (d - mean) * (d - mean));
        var smallCount = deltas.Count(d => d <= 16);

        var hist = new int[256];
        foreach (var d in deltas)
        {
            var bin = (int)Math.Min(d, 255);
            hist[bin]++;
        }

        return new DeltaProfile
        {
            MeanDelta = mean,
            StdDevDelta = Math.Sqrt(variance),
            SmallDeltaRatio = (double)smallCount / deltas.Count,
            DeltaHistogram = hist
        };
    }

    // Reads an element big-endian (MSB first). This is intentional — DeltaAnalysis targets
    // big-endian / network-order binary fields (see DeltaAnalysisTests) — so do not "fix"
    // this to little-endian without also updating the tests and callers.
    private static long ReadElement(ReadOnlySpan<byte> data, int offset, int elementSize)
    {
        long value = 0;
        for (var i = 0; i < elementSize; i++)
            value = (value << 8) | data[offset + i];
        return value;
    }

    // Absolute difference that does not throw on long.MinValue (Math.Abs(long.MinValue)
    // raises OverflowException because |MinValue| is not representable as long).
    private static long AbsDiff(long a, long b)
    {
        var d = a - b;
        return d == long.MinValue ? long.MaxValue : Math.Abs(d);
    }
}
