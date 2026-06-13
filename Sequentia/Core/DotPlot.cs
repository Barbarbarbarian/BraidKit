namespace Sequentia.Core;

public class DotPlotCell
{
    public int Row { get; init; }
    public int Col { get; init; }
    public double Similarity { get; init; }
}

public class DotPlotResult
{
    public DotPlotCell[] Cells { get; init; } = [];
    public int Rows { get; init; }
    public int Cols { get; init; }
    public int WindowSize { get; init; }
    public int StepSize { get; init; }
}

public static class DotPlot
{
    public static DotPlotResult Compute<T>(
        ReadOnlySpan<T> seqA,
        ReadOnlySpan<T> seqB,
        int windowSize,
        int stepSize) where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stepSize);

        var rows = WindowCount(seqA.Length, stepSize);
        var cols = WindowCount(seqB.Length, stepSize);
        var cells = new DotPlotCell[rows * cols];
        var index = 0;

        for (var r = 0; r < rows; r++)
        {
            var aStart = r * stepSize;
            var aLen = Math.Min(windowSize, seqA.Length - aStart);

            for (var c = 0; c < cols; c++)
            {
                var bStart = c * stepSize;
                var bLen = Math.Min(windowSize, seqB.Length - bStart);

                var len = Math.Min(aLen, bLen);
                var matches = 0;
                for (var k = 0; k < len; k++)
                {
                    if (seqA[aStart + k].Equals(seqB[bStart + k]))
                        matches++;
                }

                cells[index++] = new DotPlotCell
                {
                    Row = r,
                    Col = c,
                    Similarity = (double)matches / len
                };
            }
        }

        return new DotPlotResult
        {
            Cells = cells,
            Rows = rows,
            Cols = cols,
            WindowSize = windowSize,
            StepSize = stepSize
        };
    }

    private static int WindowCount(int length, int stepSize)
    {
        return (length + stepSize - 1) / stepSize;
    }
}
