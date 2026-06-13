using System.Runtime.InteropServices;

namespace Sequentia.Analysis;

/// <summary>
/// Shared default quantizers for analysis methods that map symbols to signals.
/// The default for an unquantized symbol is its deterministic numeric value; types
/// without a meaningful numeric mapping must supply an explicit quantizer.
/// </summary>
internal static class Quantizer
{
    /// <summary>
    /// Default quantizer: byte/sbyte/short/.../double/char map to their numeric value
    /// via Convert.ToDouble (deterministic across processes). Any other type throws —
    /// do NOT fall back to GetHashCode(), which is randomized per process in .NET.
    /// </summary>
    public static double Default<T>(T value) where T : IEquatable<T>
    {
        if (value is byte b) return b;
        if (value is IConvertible c) return c.ToDouble(null);
        throw new InvalidOperationException(
            $"No default quantizer for type {typeof(T)}; pass an explicit Func<T,double> quantizer.");
    }

    /// <summary>True when Default&lt;T&gt; has a meaningful, deterministic mapping for T.</summary>
    public static bool HasDefault<T>() where T : IEquatable<T>
        => typeof(T) == typeof(byte) || typeof(IConvertible).IsAssignableFrom(typeof(T));
}
