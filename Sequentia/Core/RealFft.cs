using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Sequentia.Core;

public static class RealFft
{
    /// <summary>
    /// Cooley-Tukey real FFT. Input is real-valued, output is half-complex (positive frequencies only).
    /// Length must be a power of 2 (auto zero-pads otherwise).
    /// </summary>
    public static Complex[] Forward(ReadOnlySpan<double> real)
    {
        var n = real.Length;
        var padded = NextPowerOfTwo(n);

        // Convert to SoA (Structure of Arrays): separate real and imaginary parts
        var re = new double[padded];
        var im = new double[padded];
        for (var i = 0; i < n; i++) re[i] = real[i];

        // Bit-reversal permutation on SoA
        var bits = (int)Math.Log2(padded);
        for (var i = 0; i < padded; i++)
        {
            var j = ReverseBits(i, bits);
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        // Cooley-Tukey with SIMD dispatch
        ButterflyDispatch(re, im, padded, forward: true);

        // Convert back to half-complex result
        var resultLen = padded / 2 + 1;
        var result = new Complex[resultLen];
        for (var i = 0; i < resultLen; i++)
            result[i] = new Complex(re[i], im[i]);
        return result;
    }

    public static double[] Inverse(Complex[] spectrum)
    {
        // A half-complex spectrum shorter than 2 implies padded == 0, which would index into
        // zero-length arrays below. A length-1 spectrum is pure DC -> a length-1 constant.
        if (spectrum.Length < 2)
            return spectrum.Length == 1 ? [spectrum[0].Real] : [];

        var halfLen = spectrum.Length - 1;
        var padded = halfLen * 2;

        // Forward only ever emits spectra of length 2^k+1 (padded == 2^k), but Inverse is
        // public — reject anything that isn't a power of two, since the radix-2 bit-reversal
        // and butterfly only work on powers of two.
        if ((padded & (padded - 1)) != 0)
            throw new ArgumentException(
                $"Inverse requires a half-complex spectrum of length 2^k+1 (got {spectrum.Length}).",
                nameof(spectrum));

        // Convert to SoA
        var re = new double[padded];
        var im = new double[padded];
        for (var i = 0; i < spectrum.Length; i++)
        {
            re[i] = spectrum[i].Real;
            im[i] = spectrum[i].Imaginary;
        }
        // Mirror for negative frequencies (conjugate symmetry)
        for (var i = 1; i < halfLen; i++)
        {
            re[padded - i] = spectrum[i].Real;
            im[padded - i] = -spectrum[i].Imaginary;
        }

        // Bit-reversal permutation on SoA
        var bits = (int)Math.Log2(padded);
        for (var i = 0; i < padded; i++)
        {
            var j = ReverseBits(i, bits);
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        // IFFT butterfly
        ButterflyDispatch(re, im, padded, forward: false);

        var result = new double[padded];
        for (var i = 0; i < padded; i++)
            result[i] = re[i] / padded;

        return result;
    }

    // ═══════════════════════════════════════════════════════════
    // SIMD dispatch — AVX2 (4x) > Vector128 (2x) > scalar
    // ═══════════════════════════════════════════════════════════

    private static void ButterflyDispatch(double[] re, double[] im, int padded, bool forward)
    {
        if (Avx2.IsSupported)
            ButterflyAvx2(re, im, padded, forward);
        else if (Vector128.IsHardwareAccelerated)
            ButterflySoa(re, im, padded, forward);
        else
            ButterflyScalar(re, im, padded, forward);
    }

    // ═══════════════════════════════════════════════════════════
    // AVX2 SIMD — processes 4 butterflies per iteration (Vector256)
    // ═══════════════════════════════════════════════════════════

    private static void ButterflyAvx2(double[] re, double[] im, int padded, bool forward)
    {
        for (var len = 2; len <= padded; len *= 2)
        {
            var halfLen = len / 2;
            var angle = forward ? -2.0 * Math.PI / len : 2.0 * Math.PI / len;
            var wlenRe = Math.Cos(angle);
            var wlenIm = Math.Sin(angle);

            for (var i = 0; i < padded; i += len)
            {
                var wr = 1.0;
                var wi = 0.0;
                var j = 0;

                for (; j + 3 < halfLen; j += 4)
                {
                    var uIdx = i + j;
                    var vIdx = i + j + halfLen;

                    // Load 4 consecutive values from SoA arrays
                    var uRe = Vector256.LoadUnsafe(ref re[uIdx]);
                    var uIm = Vector256.LoadUnsafe(ref im[uIdx]);
                    var vRe = Vector256.LoadUnsafe(ref re[vIdx]);
                    var vIm = Vector256.LoadUnsafe(ref im[vIdx]);

                    // Compute w values for 4 consecutive iterations
                    var w1r = wr * wlenRe - wi * wlenIm;
                    var w1i = wr * wlenIm + wi * wlenRe;
                    var w2r = w1r * wlenRe - w1i * wlenIm;
                    var w2i = w1r * wlenIm + w1i * wlenRe;
                    var w3r = w2r * wlenRe - w2i * wlenIm;
                    var w3i = w2r * wlenIm + w2i * wlenRe;

                    var vwRe = Vector256.Create(wr, w1r, w2r, w3r);
                    var vwIm = Vector256.Create(wi, w1i, w2i, w3i);

                    // Complex multiply v * w
                    var vwResRe = Avx2.Subtract(
                        Avx2.Multiply(vRe, vwRe),
                        Avx2.Multiply(vIm, vwIm));
                    var vwResIm = Avx2.Add(
                        Avx2.Multiply(vRe, vwIm),
                        Avx2.Multiply(vIm, vwRe));

                    // Butterfly: top = u + vw, bottom = u - vw
                    Avx2.Add(uRe, vwResRe).StoreUnsafe(ref re[uIdx]);
                    Avx2.Add(uIm, vwResIm).StoreUnsafe(ref im[uIdx]);
                    Avx2.Subtract(uRe, vwResRe).StoreUnsafe(ref re[vIdx]);
                    Avx2.Subtract(uIm, vwResIm).StoreUnsafe(ref im[vIdx]);

                    // Advance w by 4 steps
                    var w4r = w3r * wlenRe - w3i * wlenIm;
                    var w4i = w3r * wlenIm + w3i * wlenRe;
                    wr = w4r;
                    wi = w4i;
                }

                // Scalar tail (less than 4 remaining)
                for (; j < halfLen; j++)
                {
                    var uIdx = i + j;
                    var vIdx = i + j + halfLen;
                    var vr = re[vIdx]; var vi = im[vIdx];
                    var vwr = vr * wr - vi * wi;
                    var vwi = vr * wi + vi * wr;
                    re[vIdx] = re[uIdx] - vwr; im[vIdx] = im[uIdx] - vwi;
                    re[uIdx] = re[uIdx] + vwr; im[uIdx] = im[uIdx] + vwi;
                    var nwr = wr * wlenRe - wi * wlenIm;
                    var nwi = wr * wlenIm + wi * wlenRe;
                    wr = nwr; wi = nwi;
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════
    // Scalar fallback — operates on SoA arrays
    // ═══════════════════════════════════════════════════════════

    private static void ButterflyScalar(double[] re, double[] im, int padded, bool forward)
    {
        for (var len = 2; len <= padded; len *= 2)
        {
            var halfLen = len / 2;
            var angle = forward ? -2.0 * Math.PI / len : 2.0 * Math.PI / len;
            var wlenRe = Math.Cos(angle);
            var wlenIm = Math.Sin(angle);

            for (var i = 0; i < padded; i += len)
            {
                var wr = 1.0;
                var wi = 0.0;

                for (var j = 0; j < halfLen; j++)
                {
                    var uIdx = i + j;
                    var vIdx = i + j + halfLen;

                    // v * w
                    var vr = re[vIdx];
                    var vi = im[vIdx];
                    var vwRe = vr * wr - vi * wi;
                    var vwIm = vr * wi + vi * wr;

                    // u + vw, u - vw
                    re[vIdx] = re[uIdx] - vwRe;
                    im[vIdx] = im[uIdx] - vwIm;
                    re[uIdx] = re[uIdx] + vwRe;
                    im[uIdx] = im[uIdx] + vwIm;

                    // w *= wlen
                    var nextWr = wr * wlenRe - wi * wlenIm;
                    var nextWi = wr * wlenIm + wi * wlenRe;
                    wr = nextWr;
                    wi = nextWi;
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════
    // SIMD butterfly — processes 2 butterflies per iteration
    // SoA format: NO deinterleave/reinterleave overhead
    // ═══════════════════════════════════════════════════════════

    private static void ButterflySoa(double[] re, double[] im, int padded, bool forward)
    {
        for (var len = 2; len <= padded; len *= 2)
        {
            var halfLen = len / 2;
            var angle = forward ? -2.0 * Math.PI / len : 2.0 * Math.PI / len;
            var wlenRe = Math.Cos(angle);
            var wlenIm = Math.Sin(angle);
            // wlen^2 for stride-2 advance
            var wlenSqRe = wlenRe * wlenRe - wlenIm * wlenIm;
            var wlenSqIm = 2.0 * wlenRe * wlenIm;

            for (var i = 0; i < padded; i += len)
            {
                var wr = 1.0;
                var wi = 0.0;
                var j = 0;

                if (halfLen >= 2)
                {
                    for (; j < halfLen - 1; j += 2)
                    {
                        var uIdx = i + j;
                        var vIdx = i + j + halfLen;

                        // Load 2 consecutive values from contiguous SoA arrays
                        var uRe = Vector128.LoadUnsafe(ref re[uIdx]);
                        var uIm = Vector128.LoadUnsafe(ref im[uIdx]);
                        var vRe = Vector128.LoadUnsafe(ref re[vIdx]);
                        var vIm = Vector128.LoadUnsafe(ref im[vIdx]);

                        // w_j and w_{j+1}
                        var wr1 = wr * wlenRe - wi * wlenIm;
                        var wi1 = wr * wlenIm + wi * wlenRe;

                        var wRe = Vector128.Create(wr, wr1);
                        var wIm = Vector128.Create(wi, wi1);

                        // Complex multiply v * w
                        var vwRe = Vector128.Subtract(
                            Vector128.Multiply(vRe, wRe),
                            Vector128.Multiply(vIm, wIm));
                        var vwIm = Vector128.Add(
                            Vector128.Multiply(vRe, wIm),
                            Vector128.Multiply(vIm, wRe));

                        // Butterfly: top = u + vw, bottom = u - vw
                        Vector128.StoreUnsafe(Vector128.Add(uRe, vwRe), ref re[uIdx]);
                        Vector128.StoreUnsafe(Vector128.Add(uIm, vwIm), ref im[uIdx]);
                        Vector128.StoreUnsafe(Vector128.Subtract(uRe, vwRe), ref re[vIdx]);
                        Vector128.StoreUnsafe(Vector128.Subtract(uIm, vwIm), ref im[vIdx]);

                        // Advance w by 2 steps
                        var nextWr = wr1 * wlenRe - wi1 * wlenIm;
                        var nextWi = wr1 * wlenIm + wi1 * wlenRe;
                        wr = nextWr;
                        wi = nextWi;
                    }
                }

                // Scalar tail for remaining element (halfLen odd)
                for (; j < halfLen; j++)
                {
                    var uIdx = i + j;
                    var vIdx = i + j + halfLen;

                    var vr = re[vIdx];
                    var vi = im[vIdx];
                    var vwRe = vr * wr - vi * wi;
                    var vwIm = vr * wi + vi * wr;

                    re[vIdx] = re[uIdx] - vwRe;
                    im[vIdx] = im[uIdx] - vwIm;
                    re[uIdx] = re[uIdx] + vwRe;
                    im[uIdx] = im[uIdx] + vwIm;

                    var nextWr = wr * wlenRe - wi * wlenIm;
                    var nextWi = wr * wlenIm + wi * wlenRe;
                    wr = nextWr;
                    wi = nextWi;
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════
    // Public analysis methods (unchanged)
    // ═══════════════════════════════════════════════════════════

    public static double[] PowerSpectrum(Complex[] spectrum)
    {
        var result = new double[spectrum.Length];
        for (var i = 0; i < spectrum.Length; i++)
            result[i] = spectrum[i].Magnitude * spectrum[i].Magnitude;
        return result;
    }

    public static double SpectralEntropy(Complex[] spectrum)
    {
        var ps = PowerSpectrum(spectrum);
        var total = 0.0;
        foreach (var p in ps) total += p;
        if (total == 0) return 0;

        var entropy = 0.0;
        foreach (var p in ps)
        {
            if (p > 0)
            {
                var prob = p / total;
                entropy -= prob * Math.Log2(prob);
            }
        }
        return entropy;
    }

    private static int NextPowerOfTwo(int n)
    {
        // 2^30 is the largest power of two that fits in a positive int (2^31 overflows).
        // Inputs above that cannot be FFT'd in this implementation.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 1 << 30,
            "FFT input exceeds the maximum supported size (2^30 elements).");
        var p = 1;
        while (p < n) p <<= 1;
        return p;
    }

    private static int ReverseBits(int x, int bits)
    {
        var result = 0;
        for (var i = 0; i < bits; i++)
        {
            result = (result << 1) | (x & 1);
            x >>= 1;
        }
        return result;
    }
}
