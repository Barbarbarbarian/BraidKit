using BraidKit.Core.Analysis;
using BraidKit.Core.Sequences;

namespace BraidKit.Tests.Analysis;

public class KmerVectorTests
{
    private const float Tol = 1e-6f;

    private static byte[] Encode(string seq) => NucleotideHelper.Parse(seq);

    [Theory]
    [InlineData(1, 4)]
    [InlineData(2, 16)]
    [InlineData(3, 64)]
    [InlineData(4, 256)]
    [InlineData(5, 1024)]
    public void Frequency_Dimension_IsFourToTheK(int k, int expectedDim)
    {
        var seq = Encode("ACGTACGTACGTACGTACGTACGT");
        var vec = KmerVector.Frequency(seq, k);
        Assert.Equal(expectedDim, vec.Length);
        Assert.Equal(expectedDim, KmerVector.DimFor(k));
    }

    [Fact]
    public void Frequency_SumsToOne_OnMixedSequence()
    {
        // 18S-scale window: enough variety to exercise many k-mers.
        var seq = Encode(string.Concat(Enumerable.Repeat("ACGTACGTGCAATCGGTTAACGGCC", 80)));
        var vec = KmerVector.Frequency(seq, 4);
        Assert.Equal(256, vec.Length);
        var sum = vec.Sum();
        Assert.Equal(1.0, sum, Tol);
    }

    [Fact]
    public void Frequency_SumsToOne_OnRealisticLength()
    {
        // ~1800 bp of pseudo-random ACGT — mirrors the 18S use case the primitive is built for.
        var rng = new Random(42);
        var chars = new char[1800];
        var bases = "ACGT";
        for (int i = 0; i < chars.Length; i++)
            chars[i] = bases[rng.Next(4)];
        var seq = Encode(new string(chars));
        var vec = KmerVector.Frequency(seq, 4);
        var sum = vec.Sum();
        Assert.Equal(1.0, sum, Tol);
        // Most of the 256 k-mers should be observed at this length.
        Assert.True(vec.Count(v => v > 0) > 200);
    }

    [Fact]
    public void Frequency_Homopolymer_ConcentratesAtKnownIndex()
    {
        // "AAAA" → base-4 index 0*4^3 + 0*4^2 + 0*4 + 0 = 0. All mass at index 0.
        var seq = Encode("AAAAAAAAAAAAAAAAAAAA");
        var vec = KmerVector.Frequency(seq, 4);
        Assert.Equal(1.0f, vec[0], Tol);
        for (int i = 1; i < 256; i++)
            Assert.Equal(0f, vec[i]);
    }

    [Fact]
    public void Frequency_AllT_ConcentratesAtMaxIndex()
    {
        // "TTTT" → base-4 index 1*4^3 + 1*4^2 + 1*4 + 1 = 85... but the encoding is MSB-first
        // with T=1, so index = 01010101_2 = 0x55 = 85. Verify the deterministic mapping.
        var seq = Encode("TTTTTTTTTTTTTTTTTTTT");
        var vec = KmerVector.Frequency(seq, 4);
        // Find the single non-zero index.
        int nonZero = -1;
        for (int i = 0; i < 256; i++)
            if (vec[i] > 0) { nonZero = i; break; }
        // TTTT = 1,1,1,1 → binary 01 01 01 01 = 0b01010101 = 85.
        Assert.Equal(0b01010101, nonZero);
        Assert.Equal(1.0f, vec[nonZero], Tol);
    }

    [Fact]
    public void Frequency_ACGTRepeat_HitsDeterministicIndex()
    {
        // "ACGT" → A(0) C(2) G(3) T(1) → base-4 MSB-first = 0 2 3 1 = 0*64 + 2*16 + 3*4 + 1 = 45.
        var seq = Encode("ACGTACGTACGTACGT");
        var vec = KmerVector.Frequency(seq, 4);
        // Exactly one k-mer (the cyclic shift) dominates; ACGT and its 3 rotations all map to
        // different indices but here only the 4 rotations of the ACGT repeat appear.
        var nonZero = Enumerable.Range(0, 256).Where(i => vec[i] > 0).ToList();
        Assert.Equal(4, nonZero.Count);          // ACGT, CGTA, GTAC, TACG
        Assert.Contains(45, nonZero);            // ACGT
        var sum = nonZero.Sum(i => vec[i]);
        Assert.Equal(1.0, sum, Tol);
    }

    [Fact]
    public void Frequency_AmbiguityCodes_AreSkipped()
    {
        // A single N invalidates the 4 windows that overlap it (positions 0..3 for k=4 at index 3),
        // but windows elsewhere are still counted. Compare a clean sequence vs one with an N
        // spliced in the middle: both must still sum to 1.0 (skipped windows excluded from denom).
        var clean = Encode("ACGTACGTACGTACGTACGTACGTACGTACGT");
        var withN = Encode("ACGTACGTACGTACGTNACGTACGTACGTACGT");
        var v1 = KmerVector.Frequency(clean, 4);
        var v2 = KmerVector.Frequency(withN, 4);
        Assert.Equal(1.0, v1.Sum(), Tol);
        Assert.Equal(1.0, v2.Sum(), Tol);
        // The two vectors differ — the N shifted the composition.
        Assert.NotEqual(v1.ToArray(), v2.ToArray());
    }

    [Fact]
    public void Frequency_GapIsTreatedAsAmbiguous()
    {
        var seq = Encode("ACGTACGT-ACGTACGTACGTACGT");
        var vec = KmerVector.Frequency(seq, 4);
        Assert.Equal(1.0, vec.Sum(), Tol);
    }

    [Fact]
    public void Frequency_ShorterThanK_ReturnsZeroVector()
    {
        var seq = Encode("AC");   // length 2 < k=4
        var vec = KmerVector.Frequency(seq, 4);
        Assert.Equal(256, vec.Length);
        Assert.Equal(0f, vec.Sum());
    }

    [Fact]
    public void Frequency_Deterministic_SameInputSameOutput()
    {
        var seq = Encode("GATTACAGATTACAGATTACA");
        var a = KmerVector.Frequency(seq, 4);
        var b = KmerVector.Frequency(seq, 4);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Frequency_DifferentSequences_DifferentVectors()
    {
        var a = KmerVector.Frequency(Encode("AAAAAAAAAAAAAAAA"), 4);
        var b = KmerVector.Frequency(Encode("GGGGGGGGGGGGGGGG"), 4);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Frequency_InvalidK_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KmerVector.Frequency(Encode("ACGT"), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => KmerVector.Frequency(Encode("ACGT"), 11));
    }

    // ── CompositionVector ──

    [Fact]
    public void CompositionVector_Homopolymer_HasZeroBackgroundCorrectedSignal()
    {
        // A pure A homopolymer: every (k-1)-mer and k-mer is AAAA, the Markov expectation is
        // exactly met, so cv = 0 everywhere (within float tolerance).
        var seq = Encode("AAAAAAAAAAAAAAAAAAAA");
        var cv = KmerVector.CompositionVector(seq, 4);
        Assert.Equal(256, cv.Length);
        foreach (var v in cv)
            Assert.True(Math.Abs(v) < 1e-4f, $"expected ~0, got {v}");
    }

    [Fact]
    public void CompositionVector_RequiresKAtLeastTwo()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => KmerVector.CompositionVector(Encode("ACGTACGT"), 1));
    }

    [Fact]
    public void CompositionVector_DoesNotSumToOne()
    {
        // By construction cv is a deviation vector, not a distribution — its sum is unconstrained.
        var seq = Encode(string.Concat(Enumerable.Repeat("ACGTACGTGCAATCGG", 40)));
        var cv = KmerVector.CompositionVector(seq, 4);
        var sum = cv.Sum();
        // Just assert it is NOT normalized to 1 (it could coincidentally be near 1, but not exactly).
        Assert.True(Math.Abs(sum - 1.0) > 1e-3, $"cv sum unexpectedly ~1.0: {sum}");
    }

    [Fact]
    public void CompositionVector_ClampedToRange()
    {
        // Rare k-mers in a biased sequence produce extreme deviations that the CVTree clamp
        // bounds to [-1, 3].
        var rng = new Random(7);
        var chars = new char[600];
        var bases = "ACGTTTTT";   // T-biased → strong over/under-representation of T-rich k-mers
        for (int i = 0; i < chars.Length; i++)
            chars[i] = bases[rng.Next(bases.Length)];
        var cv = KmerVector.CompositionVector(Encode(new string(chars)), 4);
        foreach (var v in cv)
        {
            Assert.True(v >= -1f - 1e-5f, $"cv below -1: {v}");
            Assert.True(v <= 3f + 1e-5f, $"cv above 3: {v}");
        }
    }

    [Fact]
    public void CompositionVector_ShortSequence_ReturnsZeros()
    {
        var cv = KmerVector.CompositionVector(Encode("AC"), 4);   // too short for k=4
        Assert.Equal(256, cv.Length);
        Assert.Equal(0f, cv.Sum());
    }
}
