using Sequentia.Core;

namespace Sequentia.Analysis;

public static class SpectralEntropyAnalysis
{
    public static double Compute<T>(ReadOnlySpan<T> data, Func<T, double>? quantizer = null)
        where T : IEquatable<T>
    {
        var signal = Quantize(data, quantizer);
        var spectrum = RealFft.Forward(signal);
        return RealFft.SpectralEntropy(spectrum);
    }

    public static double[] Sliding<T>(ReadOnlySpan<T> data, int windowSize, int step = 256)
        where T : IEquatable<T>
    {
        var q = GetQuantizer<T>();
        var results = new List<double>();

        for (var i = 0; i + windowSize <= data.Length; i += step)
        {
            var window = data.Slice(i, windowSize);
            var signal = Quantize(window, q);
            var spectrum = RealFft.Forward(signal);
            results.Add(RealFft.SpectralEntropy(spectrum));
        }

        return results.ToArray();
    }

    private static double[] Quantize<T>(ReadOnlySpan<T> data, Func<T, double>? quantizer)
        where T : IEquatable<T>
    {
        var q = quantizer ?? (x => x is byte b ? b : x!.GetHashCode());
        var signal = new double[data.Length];
        for (var i = 0; i < data.Length; i++) signal[i] = q(data[i]);
        return signal;
    }

    private static Func<T, double> GetQuantizer<T>() where T : IEquatable<T>
        => x => x is byte b ? b : x!.GetHashCode();
}

public static class OneOverF
{
    public enum NoiseClass { White, Pink, Brown, Unknown }

    public static double EstimateBeta(double[] powerSpectrum)
    {
        if (powerSpectrum.Length < 4) return 0;

        // Fit log(P(f)) = -beta * log(f) + C
        var n = 0;
        var sumX = 0.0;
        var sumY = 0.0;
        var sumXY = 0.0;
        var sumX2 = 0.0;

        for (var i = 1; i < powerSpectrum.Length && i < 1024; i++)
        {
            if (powerSpectrum[i] <= 0) continue;
            var x = Math.Log(i);
            var y = Math.Log(powerSpectrum[i]);
            sumX += x;
            sumY += y;
            sumXY += x * y;
            sumX2 += x * x;
            n++;
        }

        if (n < 4) return 0;
        var denom = n * sumX2 - sumX * sumX;
        if (denom == 0) return 0;
        return -(n * sumXY - sumX * sumY) / denom;
    }

    public static NoiseClass Classify(double beta)
        => beta switch
        {
            < 0.3 => NoiseClass.White,
            < 1.3 => NoiseClass.Pink,
            _     => NoiseClass.Brown
        };
}
