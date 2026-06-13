using Sequentia.Core;

namespace Sequentia.Analysis;

public class AutocorrResult
{
    public List<AutocorrPeak> Peaks { get; init; } = [];
    public double[] Values { get; init; } = [];
}

public class AutocorrPeak
{
    public int Lag { get; init; }
    public double Value { get; init; }
    public double ZScore { get; init; }
}

public static class Autocorrelation
{
    public static AutocorrResult Analyze<T>(
        ReadOnlySpan<T> data, int maxLag, Func<T, double>? quantizer = null)
        where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLag, 1);

        var signal = new double[data.Length];
        var q = quantizer ?? (x => Quantizer.Default(x));
        for (var i = 0; i < data.Length; i++) signal[i] = q(data[i]);

        // Degenerate input (< 2 samples) makes RealFft.Inverse index into a zero-length
        // buffer (padded == 0). Bail out BEFORE the FFT — the old len<3 guard ran after it.
        if (signal.Length < 2)
            return new AutocorrResult { Peaks = [], Values = [] };

        // Wiener-Khinchin: autocorrelation = IFFT(|FFT|²)
        var spectrum = RealFft.Forward(signal);
        var ps = RealFft.PowerSpectrum(spectrum);

        // Build half-complex spectrum from real power spectrum for Inverse
        var psComplex = new System.Numerics.Complex[ps.Length];
        for (var i = 0; i < ps.Length; i++)
            psComplex[i] = new System.Numerics.Complex(ps[i], 0);

        var autocorr = RealFft.Inverse(psComplex);

        // Truncate to maxLag
        var len = Math.Min(maxLag, autocorr.Length);
        var values = new double[len];
        Array.Copy(autocorr, values, len);

        // Need at least 3 values (lag 0 plus a neighbour on each side) to detect a peak; below
        // that there is nothing to find, and returning early avoids mean = sum / 0 (NaN).
        if (len < 3)
            return new AutocorrResult { Peaks = [], Values = values };

        // Find peaks
        var n = len - 1;  // exclude lag 0
        var sum = 0.0;
        var sumSq = 0.0;
        for (var i = 1; i < len; i++)
        {
            sum += values[i];
            sumSq += values[i] * values[i];
        }
        var mean = sum / n;
        var variance = n > 1 ? (sumSq - sum * sum / n) / (n - 1) : 0;
        // The one-pass formula can produce a tiny negative value due to floating-point
        // cancellation on a near-constant signal; clamp before Sqrt to avoid NaN std.
        var std = Math.Sqrt(Math.Max(0, variance));

        var peaks = new List<AutocorrPeak>();
        for (var i = 2; i < len - 1; i++)
        {
            if (values[i] > values[i - 1] && values[i] > values[i + 1] && values[i] > mean + 2 * std)
            {
                var z = std > 0 ? (values[i] - mean) / std : 0;
                peaks.Add(new AutocorrPeak { Lag = i, Value = values[i], ZScore = z });
            }
        }

        return new AutocorrResult { Peaks = peaks, Values = values };
    }
}
