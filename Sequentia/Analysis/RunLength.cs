namespace Sequentia.Analysis;

public class RleProfile
{
    public int MaxRun { get; init; }
    public double AverageRun { get; init; }
    public int TotalRuns { get; init; }
    public int[] RunLengthDistribution { get; init; } = [];
}

public static class RunLength
{
    public static RleProfile Analyze<T>(ReadOnlySpan<T> data)
        where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfZero(data.Length);

        var runs = new List<int>();
        var currentRun = 1;

        for (var i = 1; i < data.Length; i++)
        {
            if (data[i].Equals(data[i - 1]))
            {
                currentRun++;
            }
            else
            {
                runs.Add(currentRun);
                currentRun = 1;
            }
        }
        runs.Add(currentRun);

        var maxLen = runs.Count > 0 ? runs.Max() : 0;
        var dist = new int[maxLen + 1];
        foreach (var r in runs)
            dist[r]++;

        return new RleProfile
        {
            MaxRun = runs.Count > 0 ? runs.Max() : 0,
            AverageRun = runs.Count > 0 ? runs.Average() : 0,
            TotalRuns = runs.Count,
            RunLengthDistribution = dist
        };
    }
}
