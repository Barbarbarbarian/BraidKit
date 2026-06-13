using System.Numerics;

namespace Sequentia.Core;

/// <summary>
/// Supported wavelet families.
/// </summary>
public enum WaveletKind { Haar, Daubechies4 }

/// <summary>
/// Single-level discrete wavelet decomposition.
/// Splits a signal into approximation (low-frequency, smoothed) and
/// detail (high-frequency, sharp transitions) coefficients.
/// The input length must be even.
///
/// Boundary handling: Haar is energy-preserving at the boundary. Daubechies-4 uses a
/// <b>circular</b> boundary — the last coefficients wrap samples from the signal start into
/// the end. For non-periodic finite signals this introduces boundary artifacts in the final
/// few coefficients; treat them as less reliable or pad/extend the signal if that matters.
/// </summary>
public static class WaveletTransform
{
    /// <summary>
    /// Single-level decomposition. Returns (approximation, detail) coefficient arrays,
    /// each half the length of the input.
    /// </summary>
    public static (double[] Approx, double[] Detail) Decompose(
        ReadOnlySpan<double> signal, WaveletKind kind = WaveletKind.Haar)
    {
        if (signal.Length < 2)
            throw new ArgumentException("Signal must have at least 2 elements.");
        if (signal.Length % 2 != 0)
            throw new ArgumentException("Signal length must be even.");

        var half = signal.Length / 2;
        var approx = new double[half];
        var detail = new double[half];

        if (kind == WaveletKind.Haar)
            DecomposeHaar(signal, approx, detail);
        else
            DecomposeDaubechies4(signal, approx, detail);

        return (approx, detail);
    }

    /// <summary>
    /// Multi-level decomposition. Each level decomposes the approximation
    /// from the previous level. Returns a list of (approx, detail) pairs,
    /// from finest (level 1) to coarsest (level N).
    /// </summary>
    public static List<(double[] Approx, double[] Detail)> DecomposeMultiLevel(
        ReadOnlySpan<double> signal, int levels, WaveletKind kind = WaveletKind.Haar)
    {
        var results = new List<(double[], double[])>();
        var current = signal.ToArray();

        for (var level = 0; level < levels && current.Length >= 2; level++)
        {
            // Pad to even if needed
            if (current.Length % 2 != 0)
            {
                var padded = new double[current.Length + 1];
                Array.Copy(current, padded, current.Length);
                padded[^1] = current[^1]; // repeat last value
                current = padded;
            }

            var (approx, detail) = Decompose(current, kind);
            results.Add((approx, detail));
            current = approx;
        }

        return results;
    }

    // ── Haar wavelet ──

    private static void DecomposeHaar(ReadOnlySpan<double> signal,
        double[] approx, double[] detail)
    {
        var invSqrt2 = 1.0 / Math.Sqrt(2);
        for (var i = 0; i < approx.Length; i++)
        {
            var a = signal[2 * i];
            var b = signal[2 * i + 1];
            approx[i] = (a + b) * invSqrt2;
            detail[i] = (a - b) * invSqrt2;
        }
    }

    // ── Daubechies-4 wavelet (4-tap orthogonal filter) ──

    // Daubechies-4 scaling (low-pass) and wavelet (high-pass) coefficients
    private static readonly double[] Db4_Lo = [
        (1 + Math.Sqrt(3)) / (4 * Math.Sqrt(2)),
        (3 + Math.Sqrt(3)) / (4 * Math.Sqrt(2)),
        (3 - Math.Sqrt(3)) / (4 * Math.Sqrt(2)),
        (1 - Math.Sqrt(3)) / (4 * Math.Sqrt(2))
    ];

    private static readonly double[] Db4_Hi = [
        Db4_Lo[3], -Db4_Lo[2], Db4_Lo[1], -Db4_Lo[0]
    ];

    private static void DecomposeDaubechies4(ReadOnlySpan<double> signal,
        double[] approx, double[] detail)
    {
        var n = signal.Length;
        for (var i = 0; i < approx.Length; i++)
        {
            var idx = 2 * i;
            var a = 0.0;
            var d = 0.0;

            for (var k = 0; k < 4; k++)
            {
                var pos = (idx + k) % n; // circular boundary for Daubechies-4
                a += Db4_Lo[k] * signal[pos];
                d += Db4_Hi[k] * signal[pos];
            }

            approx[i] = a;
            detail[i] = d;
        }
    }
}
