using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Sequentia.Analysis;

/// <summary>
/// Normalized Compression Distance (NCD) — a universal, training-free
/// similarity metric based on the normalized information distance.
///
/// NCD depends on the compressor's cross-sequence match sensitivity: C(xy) must shrink
/// relative to C(x)+C(y) when x and y share substrings. Raw DEFLATE (LZ77 + Huffman, no
/// per-sequence context modeling) maximizes this sensitivity; context-modeled compressors
/// like Brotli suppress cross-matches (measured ~1/5 the cross-saving of DEFLATE on
/// diverged sequences) and saturate NCD near 1.0. DEFLATE is also near-symmetric, a
/// property NCD's "normal compressor" assumption requires (LZ78 phrase counts are not).
/// Uses raw <c>DeflateStream</c> (no framing) for byte data; LZ78 phrase count as the
/// generic fallback for non-byte types (no byte representation available).
/// </summary>
public static class Ncd
{
    /// <summary>
    /// Compute NCD between two sequences.
    /// NCD(x,y) = (C(xy) - min(C(x), C(y))) / max(C(x), C(y))
    /// Returns 0 for identical sequences, ~1 for unrelated, >1 for
    /// sequences that are further apart than random.
    /// </summary>
    public static double Compute<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : IEquatable<T>
    {
        var ca = CompressedSize(a);
        var cb = CompressedSize(b);
        var cab = CompressedSizeConcat(a, b);

        var min = Math.Min(ca, cb);
        var max = Math.Max(ca, cb);
        if (max == 0) return 0;
        return (cab - min) / max;
    }

    /// <summary>
    /// Compute a pairwise NCD distance matrix from multiple sequences.
    /// Pre-computes individual compressed sizes once, then computes
    /// pair NCDs in parallel with balanced workload distribution.
    /// </summary>
    public static double[,] DistanceMatrix<T>(T[][] sequences)
        where T : IEquatable<T>
    {
        var n = sequences.Length;
        var matrix = new double[n, n];

        for (var i = 0; i < n; i++)
            matrix[i, i] = 0;

        if (n < 2) return matrix;

        // Pre-compute individual compressed sizes (once per sequence)
        var compressedSizes = new double[n];
        Parallel.For(0, n, i =>
        {
            compressedSizes[i] = CompressedSize<T>(sequences[i]);
        });

        // Flatten upper-triangular index pairs for balanced parallel work
        var pairs = new (int I, int J)[n * (n - 1) / 2];
        var idx = 0;
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
                pairs[idx++] = (i, j);

        Parallel.ForEach(pairs, pair =>
        {
            var d = ComputeFromCached<T>(
                sequences[pair.I], sequences[pair.J],
                compressedSizes[pair.I], compressedSizes[pair.J]);
            matrix[pair.I, pair.J] = d;
            matrix[pair.J, pair.I] = d;
        });

        return matrix;
    }

    private static double ComputeFromCached<T>(
        ReadOnlySpan<T> a, ReadOnlySpan<T> b,
        double ca, double cb) where T : IEquatable<T>
    {
        var cab = CompressedSizeConcat(a, b);

        var min = Math.Min(ca, cb);
        var max = Math.Max(ca, cb);
        if (max == 0) return 0;
        return (cab - min) / max;
    }

    private static double CompressedSize<T>(ReadOnlySpan<T> data)
        where T : IEquatable<T>
    {
        if (data.Length == 0) return 0;

        if (typeof(T) == typeof(byte))
        {
            var bytes = MemoryMarshal.CreateReadOnlySpan(
                ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(data)),
                data.Length);
            return CompressedSizeBytes(bytes);
        }

        return Core.LzTokenizer.Parse(data).PhraseCount;
    }

    private static double CompressedSizeConcat<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : IEquatable<T>
    {
        if (a.Length == 0) return CompressedSize(b);
        if (b.Length == 0) return CompressedSize(a);

        if (typeof(T) == typeof(byte))
        {
            var bytesA = MemoryMarshal.CreateReadOnlySpan(
                ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(a)),
                a.Length);
            var bytesB = MemoryMarshal.CreateReadOnlySpan(
                ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(b)),
                b.Length);

            using var output = new MemoryStream();
            using (var ds = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                ds.Write(bytesA);
                ds.Write(bytesB);
            }
            return output.Length;
        }

        var combined = new T[a.Length + b.Length];
        a.CopyTo(combined);
        b.CopyTo(combined.AsSpan(a.Length));
        return Core.LzTokenizer.Parse<T>(combined).PhraseCount;
    }

    /// <summary>Compress byte data with raw DeflateStream (no framing) and return the compressed size.</summary>
    private static double CompressedSizeBytes(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        using (var d = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            d.Write(data);
        }
        return output.Length;
    }
}
