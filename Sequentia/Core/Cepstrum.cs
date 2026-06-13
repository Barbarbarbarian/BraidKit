using System.Numerics;

namespace Sequentia.Core;

/// <summary>
/// Cepstral analysis: detects periodic structures in the frequency domain
/// by computing the inverse Fourier transform of the log-magnitude spectrum.
///
/// Real cepstrum = IFFT(log(|FFT(signal)|))
///
/// A peak at lag k in the cepstrum means the original signal's spectrum
/// has a periodic component with period k — useful for detecting encoded
/// periodicities, echo/reflection patterns, and harmonic structures.
/// </summary>
public static class Cepstrum
{
    /// <summary>
    /// Compute the real cepstrum of a signal.
    /// Steps: zero-pad to power-of-2 → FFT → log magnitude → IFFT → real part.
    /// Returns the first half of the cepstrum (quefrencies 0..N/2-1).
    /// </summary>
    public static double[] Compute(ReadOnlySpan<double> signal)
    {
        if (signal.Length < 2)
            return [0];

        // Zero-pad to power of 2
        var n = 1;
        while (n < signal.Length) n <<= 1;

        var padded = new double[n];
        signal.CopyTo(padded);

        // FFT
        var spectrum = RealFft.Forward(padded);

        // Log magnitude (add epsilon to avoid log(0))
        var logMag = new double[spectrum.Length];
        for (var i = 0; i < spectrum.Length; i++)
        {
            var mag = spectrum[i].Magnitude;
            logMag[i] = Math.Log(Math.Max(mag, 1e-15));
        }

        // Convert log-magnitude to half-spectrum (zero phase)
        var halfSpectrum = new Complex[logMag.Length];
        for (var i = 0; i < logMag.Length; i++)
            halfSpectrum[i] = new Complex(logMag[i], 0);

        // IFFT
        var timeDomain = RealFft.Inverse(halfSpectrum);

        // Return first half (real cepstrum)
        var result = new double[n / 2];
        for (var i = 0; i < result.Length; i++)
            result[i] = timeDomain[i];

        return result;
    }

    /// <summary>
    /// Compute the power cepstrum: |IFFT(log(|FFT(signal)|))|^2
    /// </summary>
    public static double[] ComputePower(ReadOnlySpan<double> signal)
    {
        var real = Compute(signal);
        for (var i = 0; i < real.Length; i++)
            real[i] *= real[i];
        return real;
    }

    /// <summary>
    /// Find significant peaks in the cepstrum (quefrencies with elevated amplitude).
    /// A peak at queferency q means the spectrum has period q.
    /// </summary>
    /// <param name="threshold">Multiplier of mean amplitude for peak detection.</param>
    /// <param name="minLag">Minimum queferency to consider (skip DC).</param>
    public static List<(int Lag, double Amplitude)> FindPeaks(
        ReadOnlySpan<double> cepstrum,
        double threshold = 2.0,
        int minLag = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minLag, 0);
        if (cepstrum.Length < 3) return [];

        // Compute mean amplitude
        var mean = 0.0;
        for (var i = minLag; i < cepstrum.Length; i++)
            mean += Math.Abs(cepstrum[i]);
        mean /= (cepstrum.Length - minLag);

        var peaks = new List<(int, double)>();
        for (var i = minLag + 1; i < cepstrum.Length - 1; i++)
        {
            if (cepstrum[i] > cepstrum[i - 1] &&
                cepstrum[i] > cepstrum[i + 1] &&
                cepstrum[i] > mean * threshold)
            {
                peaks.Add((i, cepstrum[i]));
            }
        }

        peaks.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        return peaks;
    }
}
