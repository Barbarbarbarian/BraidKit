namespace BraidKit.Core.Analysis;

/// <summary>Shared sliding-window sizing heuristics for analyzers.</summary>
internal static class Windowing
{
    /// <summary>
    /// Composition/GC sliding-window size for a sequence of length <paramref name="seqLen"/>.
    /// Used by the GC-profile, entropy, and report analyzers so they agree on windowing.
    /// (FFT-based analyzers use power-of-two windows and do not call this.)
    /// </summary>
    public static int AutoWindowSize(int seqLen)
    {
        if (seqLen < 200) return 25;
        if (seqLen < 2_000) return 50;
        if (seqLen < 20_000) return 200;
        if (seqLen < 200_000) return 1_000;
        if (seqLen < 2_000_000) return 5_000;
        return 10_000;
    }
}
