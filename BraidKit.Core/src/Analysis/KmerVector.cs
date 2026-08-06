using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

/// <summary>
/// Alignment-free sequence representation as a fixed-dimension numeric vector of k-mer
/// composition. Unlike <see cref="Sequentia.Analysis.KmerComposition"/> (which keys k-mers by
/// FNV-1a hash into a dictionary — order-uncertain, dimension floating with observed k-mers,
/// tailored for pairwise distance matrices), this produces a <b>deterministic, fixed-length
/// <c>float[]</c></b> indexed by the base-4 encoding of each k-mer (A=0, T=1, C=2, G=3 — the
/// exact byte codes assigned by <see cref="NucleotideHelper"/>/<see cref="Nucleotide"/>). That
/// invariance is required when the vector is a feature for downstream consumers that assume a
/// stable axis set: PCA projection, cosine similarity against a library, or export to a vector
/// store where every record must share one dimension.
///
/// Ambiguity codes (N and the IUPAC set R/Y/S/W/K/M/B/D/H/V — bytes ≥ 4) invalidate any window
/// they fall in: such windows are skipped entirely so the pure ACGT composition space is not
/// diluted by ambiguous bases. Gaps (<c>Nucleotide.Gap</c>=15) are likewise skipped. The result
/// is a probability vector over the <c>4^k</c> ACGT k-mers that sums to 1.0 (frequency mode) or
/// a background-corrected composition vector (cv mode).
///
/// <b>Design notes</b>:
/// - Sliding base-4 index: <c>index = ((index &lt;&lt; 2) | code) &amp; mask</c>, <c>mask = 4^k - 1</c>.
///   No dictionary allocations — a single <c>long[]</c> accumulator + one normalization pass.
/// - <see cref="Frequency"/> is the default for rRNA-length sequences (~1.5-1.9 kb): expected
///   count ~7 per 4-mer at k=4 is statistically robust without background correction.
/// - <see cref="CompositionVector"/> (CVTree / Hao Bailin composition-vector style) subtracts the
///   (k-1)-order Markov expectation to remove the phylogenetic-uninformative background. Required
///   at k=5 where expected count drops to ~1.8 per 5-mer and raw frequencies become noise-dominated.
///
/// This is a deliberate departure from the Analyzer convention (which returns formatted markdown
/// strings): the product here is a numeric vector, not a report. The class is a pure primitive —
/// no file I/O, no network, no dependencies beyond <see cref="NucleotideHelper"/>.
/// </summary>
public static class KmerVector
{
    /// <summary>
    /// Default k for rRNA-scale sequences. k=4 → 256 dimensions; expected count ~7/k-mer on an
    /// 18S (~1.8 kb) / 16S (~1.5 kb) transcript — robust without background correction.
    /// </summary>
    public const int DefaultK = 4;

    /// <summary>Maximum supported k. 4^k must fit in an <c>int</c> index and a reasonable array;
    /// k=10 (4^10 ≈ 1M dims) is the practical ceiling for a dense float[] on long sequences.</summary>
    public const int MaxK = 10;

    /// <summary>Vector dimension for a given k (4^k = 2^(2k)). k=4→256, k=5→1024.</summary>
    public static int DimFor(int k) => 1 << (2 * k);

    /// <summary>
    /// k-mer frequency vector: the fraction of valid (all-ACGT) windows that are each 4^k k-mer.
    /// Sums to 1.0 over the observed k-mers (a probability distribution). Cross-sequence
    /// comparable because it is length-normalized. The index of each k-mer is its base-4 encoding
    /// (deterministic, independent of input order), so vectors from different sequences live in a
    /// shared axis space and can be directly compared by cosine/Euclidean/PCA.
    /// </summary>
    /// <param name="seq">Encoded nucleotide bytes (see <see cref="NucleotideHelper"/>). Protein
    /// input is invalid; caller responsibility — ambiguity codes there are simply skipped.</param>
    /// <param name="k">k-mer size, 1..10.</param>
    /// <remarks>
    /// A window containing any ambiguity code (N/IUPAC, byte ≥ 4) or gap is skipped: the count of
    /// skipped windows is excluded from the denominator, so the returned vector still sums to 1.0.
    /// For a sequence shorter than k (or all-ambiguous), returns a zero vector (sum 0).
    /// </remarks>
    public static float[] Frequency(ReadOnlySpan<byte> seq, int k = DefaultK)
    {
        ValidateK(k);
        int dim = DimFor(k);
        var counts = new long[dim];
        long valid = CountKmers(seq, k, counts);
        var vec = new float[dim];
        if (valid <= 0) return vec;
        double inv = 1.0 / valid;
        for (int i = 0; i < dim; i++)
            vec[i] = (float)(counts[i] * inv);
        return vec;
    }

    /// <summary>
    /// Composition vector (CVTree / Hao Bailin style): for each k-mer, the normalized deviation of
    /// its observed count from the count expected under a (k-1)-order homogeneous Markov model
    /// built from the same sequence. <c>cv[i] = (obs[i] - exp[i]) / exp[i]</c>, clamped to [-1, 3]
    /// to suppress the long tail of compositionally noisy rare k-mers (the standard CVTree
    /// stabilization). Removes the phylogenetic-uninformative background (e.g. a GC-rich genome
    /// over-representing G/C-containing k-mers regardless of lineage), leaving the signal that
    /// reflects higher-order structure. Required at k=5 (expected count ~1.8 → raw frequencies are
    /// noise-dominated); at k=4 the background is mild and raw <see cref="Frequency"/> suffices.
    /// </summary>
    /// <remarks>
    /// Implementation: build (k-1)-mer counts in one pass; expected count of k-mer <c>x0..x(k-1)</c>
    /// is <c>(k-1)-mer_total * P(x0..x(k-2)) * P(x1..x(k-1)) / P(x1..x(k-2))</c>, the standard
    /// (k-1)-order Markov MLE from the observed (k-1)-mer and (k-2)-mer frequencies. k-mers whose
    /// expected count is 0 (a (k-1)-mer prefix/suffix never observed) get cv=0 — they carry no
    /// above-background information. The returned vector does NOT sum to 1.
    /// </remarks>
    public static float[] CompositionVector(ReadOnlySpan<byte> seq, int k = DefaultK)
    {
        ValidateK(k);
        if (k < 2)
            throw new ArgumentOutOfRangeException(nameof(k),
                "CompositionVector requires k >= 2 (needs (k-1)-order Markov background).");

        int dim = DimFor(k);
        var kmerCounts = new long[dim];
        long totalK = CountKmers(seq, k, kmerCounts);
        if (totalK <= 0) return new float[dim];

        // (k-1)-mer and (k-2)-mer counts for the Markov MLE. Reuse the sliding window — only the
        // mask width differs.
        int dimK1 = DimFor(k - 1);
        var k1Counts = new long[dimK1];
        long totalK1 = CountKmers(seq, k - 1, k1Counts);

        var dimK2 = k >= 3 ? DimFor(k - 2) : 0;
        var k2Counts = dimK2 > 0 ? new long[dimK2] : null;
        long totalK2 = k2Counts is null ? 0 : CountKmers(seq, k - 2, k2Counts);

        var vec = new float[dim];
        int shift1 = 2 * (k - 1);
        int shift2 = 2 * (k - 2);
        int maskK1 = dimK1 - 1;

        for (int i = 0; i < dim; i++)
        {
            long obs = kmerCounts[i];
            // Decompose the k-mer index i (base-4, MSB = first base) into:
            //   prefix  = x0..x(k-2)  (top k-1 bases)
            //   core    = x1..x(k-2)  (middle k-2 bases, the Markov "state")
            //   suffix  = x1..x(k-1)  (bottom k-1 bases)
            int prefix = i >> 2;                 // drop the LAST base → top (k-1) bases
            int suffix = i & maskK1;             // drop the FIRST base → bottom (k-1) bases

            // P(prefix) and P(suffix) under the (k-1)-mer distribution.
            double pPrefix = totalK1 > 0 ? (double)k1Counts[prefix] / totalK1 : 0;
            double pSuffix = totalK1 > 0 ? (double)k1Counts[suffix] / totalK1 : 0;

            // Expected frequency of the k-mer under the (k-1)-order Markov model:
            //   P(x0..x(k-1)) = P(x0..x(k-2)) * P(x1..x(k-1)) / P(x1..x(k-2))
            // The denominator P(core) comes from the (k-2)-mer distribution.
            double exp;
            if (k2Counts is null)
            {
                // k == 2: there is no (k-2)-mer; the Markov model degenerates to independence of
                // the two single bases. core is empty so P(core)=1.
                exp = totalK > 0 ? pPrefix * pSuffix * totalK : 0;
            }
            else
            {
                int core = (i >> 2) & ((1 << shift2) - 1);   // middle (k-2) bases
                // i >> 2 drops the last base; mask off the top base to leave the (k-2)-mer core.
                // Equivalently core = suffix >> 2.
                core = suffix >> 2;
                double pCore = totalK2 > 0 ? (double)k2Counts[core] / totalK2 : 0;
                if (pCore <= 0 || pPrefix <= 0 || pSuffix <= 0)
                {
                    vec[i] = 0f;   // expected count is 0 → no above-background signal
                    continue;
                }
                double pKmer = pPrefix * pSuffix / pCore;
                exp = pKmer * totalK;
            }

            if (exp <= 0)
            {
                vec[i] = 0f;
                continue;
            }
            double cv = (obs - exp) / exp;
            // CVTree-style clamp: [-1, 3]. The lower bound -1 means "never observed despite being
            // expected"; the upper bound caps the long right tail of rare-but-strong k-mers.
            if (cv < -1) cv = -1;
            else if (cv > 3) cv = 3;
            vec[i] = (float)cv;
        }
        return vec;
    }

    /// <summary>
    /// Slide a k-wide window over <paramref name="seq"/>, base-4 encoding each all-ACGT window and
    /// incrementing <paramref name="counts"/>[index]. Windows containing any ambiguity code
    /// (byte ≥ 4, i.e. N/IUPAC/gap) are dropped: the window is reset so a stray N only costs k-1
    /// neighboring windows, not the entire downstream sequence. Returns the number of valid windows
    /// counted (the frequency denominator).
    /// </summary>
    private static long CountKmers(ReadOnlySpan<byte> seq, int k, long[] counts)
    {
        int n = seq.Length - k + 1;
        if (n <= 0) return 0;

        int mask = (1 << (2 * k)) - 1;     // 4^k - 1
        int shift = 2 * (k - 1);
        long valid = 0;
        int run = 0;                       // consecutive valid bases accumulated into the window
        int index = 0;

        for (int i = 0; i < seq.Length; i++)
        {
            byte b = seq[i];
            if (b >= 4)                     // ambiguity (N/R/Y/.../gap) — invalidate the window
            {
                run = 0;
                index = 0;
                continue;
            }
            // Shift in the new base (MSB-first): index = (index << 2) | code, masked to k bases.
            index = ((index << 2) | b) & mask;
            run++;
            if (run >= k)
            {
                counts[index]++;
                valid++;
            }
        }
        return valid;
    }

    private static void ValidateK(int k)
    {
        if (k < 1 || k > MaxK)
            throw new ArgumentOutOfRangeException(nameof(k),
                $"k must be in [1, {MaxK}], got {k}.");
    }
}
