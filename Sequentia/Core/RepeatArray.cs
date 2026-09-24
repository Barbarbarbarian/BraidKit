namespace Sequentia.Core;

/// <summary>
/// Parameters for regularly-spaced repeat-array detection. Defaults follow the delimitation
/// phase of Yoon et al. 2026 and cover both CRISPR-scale arrays (repeat ~25-50 + spacer
/// ~30-70 → start-to-start ~60-130) and ART-scale arrays (repeat 15-49 + spacer 120-220 →
/// start-to-start ~135-270), both inside the default <see cref="SpacingMin"/>–<see cref="SpacingMax"/>
/// band.
/// </summary>
/// <param name="SeedLength">Length of the recurring exact word used to seed copy location. 4..16.</param>
/// <param name="MaxMismatch">Hamming tolerance between a copy and its seed (substitutions only; copies in real arrays diverge by replacement, not indel).</param>
/// <param name="MinCopies">Minimum copies in a called array.</param>
/// <param name="SpacingMin">Minimum start-to-start spacing between consecutive copies (inclusive). Values below this exclude tandem/microsatellite repeats — those are <c>RepeatsAnalyzer</c>/<c>RepeatFinder</c> territory.</param>
/// <param name="SpacingMax">Maximum start-to-start spacing (inclusive).</param>
/// <param name="SpacingTolerance">Fractional deviation tolerated around the chain's running mean spacing.</param>
/// <param name="AllowSkipOne">Accept one missing copy per chain (a spacing of ~2× the mean counts as two spacings).</param>
/// <param name="MaxSeeds">How many top recurring seed words to pursue per window.</param>
/// <param name="MinDistinctSymbols">Seed must contain at least this many distinct byte values (rejects low-complexity filler).</param>
/// <param name="MaxHomopolymer">Longest run of one byte value allowed inside a seed.</param>
/// <param name="ShuffleCount">Mononucleotide (byte) shuffles for the null distribution. 0 disables significance testing (everything reported at p = 1).</param>
/// <param name="ShuffleSeed">Fixed PRNG seed so identical input + options always produce identical output.</param>
/// <param name="SignificanceMax">Report only arrays whose chain score is reached by at most this fraction of shuffles.</param>
public sealed record RepeatArrayOptions(
    int SeedLength = 10,
    int MaxMismatch = 1,
    int MinCopies = 3,
    int SpacingMin = 60,
    int SpacingMax = 600,
    double SpacingTolerance = 0.30,
    bool AllowSkipOne = true,
    int MaxSeeds = 20,
    int MinDistinctSymbols = 3,
    int MaxHomopolymer = 6,
    int ShuffleCount = 100,
    long ShuffleSeed = 0,
    double SignificanceMax = 0.05);

/// <summary>One copy of a detected repeat: 0-based start offset into the analyzed window plus its Hamming distance to the array consensus.</summary>
/// <param name="Start">0-based offset of the copy's first byte. Surface as 1-based at the presentation layer (BraidKit CLI/MCP convention).</param>
/// <param name="Mismatches">Columns where this copy differs from the consensus.</param>
public sealed record ArrayCopy(int Start, int Mismatches);

/// <summary>
/// One detected repeat array: the consensus repeat unit, its member copies in positional
/// order, the start-to-start spacings between consecutive copies, and the significance of
/// the arrangement against byte-shuffle nulls.
/// </summary>
public sealed record RepeatArrayResult(
    byte[] Consensus,
    ArrayCopy[] Copies,
    int[] Spacings,
    double ChainScore,
    double PValue);

/// <summary>
/// Detection of <b>regularly spaced repeat arrays</b>: near-identical copies of a short
/// pattern arranged at near-constant start-to-start spacing — the structure of CRISPR
/// arrays, ART loci (array-associated reverse transcriptases), DGR repeat pairs and VNTRs.
/// This answers a different question from maximal-repeat finders (suffix-array based
/// <c>RepeatFinder</c>/<c>RepeatsAnalyzer</c>): those report <i>which</i> patterns recur
/// (an unordered bag of positions, exact matches only), while this reports whether copies
/// — including copies that match no exact repeat because they carry mismatches — are
/// <i>arranged in a spaced array</i>.
/// <para>
/// Pipeline per window (algorithm published in Yoon et al. 2026, bioRxiv,
/// "Autonomous AI agents discover reverse transcriptases with tandem repeat arrays",
/// Methods — scan + delimitation phases unified into one parameterized pass):
/// </para>
/// <list type="number">
/// <item><b>Seed discovery</b>: recurring exact <see cref="RepeatArrayOptions.SeedLength"/>-words (≥ <see cref="RepeatArrayOptions.MinCopies"/> occurrences), filtered for alphabet diversity and homopolymer runs.</item>
/// <item><b>Copy location</b>: non-overlapping windows within <see cref="RepeatArrayOptions.MaxMismatch"/> substitutions of a seed (Hamming, early-exit).</item>
/// <item><b>Spacing chain</b>: longest chain of copies whose consecutive start-to-start distances stay within <see cref="RepeatArrayOptions.SpacingTolerance"/> of the chain's running mean; one skipped copy tolerated.</item>
/// <item><b>Delimitation</b>: the repeat unit extends from the seed columns outward while ≥80% of copies agree per column (majority vote defines the consensus).</item>
/// <item><b>Scoring</b>: (copies − 1) × information content of the consensus columns relative to the window's byte composition.</item>
/// <item><b>Null</b>: the whole pipeline re-run on byte-shuffled copies of the window; an array is reported only when its score is reached by at most <see cref="RepeatArrayOptions.SignificanceMax"/> of shuffles (p = (exceedances + 1)/(N + 1)).</item>
/// </list>
/// <para>
/// Alphabet-agnostic by design (any byte encoding — DNA, protein, raw binary); domain
/// semantics stay with callers: BraidKit adds coding-repeat exclusion (mod-3 spacing inside
/// an annotated CDS) and reverse-complement palindrome detection on top. Deterministic:
/// shuffles use a fixed-seed SplitMix64, so the same input + options always yield the same
/// results. The null pass multiplies cost by (1 + <see cref="RepeatArrayOptions.ShuffleCount"/>);
/// windows of a few KB are the intended scale — restrict the region for whole-genome scans.
/// </para>
/// </summary>
public static class RepeatArray
{
    /// <summary>Seed words are packed into a 128-bit exact key, capping their length at 16 bytes.</summary>
    public const int MaxSeedLength = 16;

    private const double ConsensusFraction = 0.80;

    /// <summary>
    /// Finds all significant repeat arrays in a window. Results are filtered by the
    /// shuffle null (<see cref="RepeatArrayOptions.SignificanceMax"/>), deduplicated by
    /// covered-base overlap, and ordered by copy count (descending).
    /// </summary>
    public static List<RepeatArrayResult> Find(ReadOnlySpan<byte> data, RepeatArrayOptions? options = null)
    {
        var o = options ?? new RepeatArrayOptions();
        Validate(o);
        var results = new List<RepeatArrayResult>();
        if (data.Length < o.SeedLength + (o.MinCopies - 1) * o.SpacingMin)
            return results;

        var candidates = FindCandidates(data, o);
        if (candidates.Count == 0)
            return results;

        // Dedup before paying for the null: seeds sampled from the same array (shifted or
        // partial seeds) yield overlapping copy sets. Keep the best-scoring and drop any
        // candidate whose covered bases are mostly already covered — containment, not
        // Jaccard, so a strong full-array result absorbs a weak partial one.
        candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
        var kept = new List<Candidate>();
        foreach (var c in candidates)
        {
            var redundant = false;
            foreach (var k in kept)
                if (ContainmentFraction(k.Starts, k.BlockLength, c.Starts, c.BlockLength) >= 0.5)
                {
                    redundant = true;
                    break;
                }
            if (!redundant)
                kept.Add(c);
        }

        var nullScores = NullScores(data, o);
        foreach (var c in kept)
        {
            var exceedances = 0;
            foreach (var s in nullScores)
                if (s >= c.Score)
                    exceedances++;
            var p = (exceedances + 1.0) / (nullScores.Length + 1.0);
            // ShuffleCount == 0 disables significance testing: report everything at p = 1.
            if (o.ShuffleCount > 0 && p > o.SignificanceMax)
                continue;
            results.Add(new RepeatArrayResult(c.Consensus, c.Copies, c.Spacings, c.Score, p));
        }

        results.Sort((a, b) => b.Copies.Length.CompareTo(a.Copies.Length));
        return results;
    }

    /// <summary>
    /// Recurring exact seed words: every <see cref="RepeatArrayOptions.SeedLength"/>-word
    /// occurring at least <see cref="RepeatArrayOptions.MinCopies"/> times, filtered for
    /// diversity (≥ <see cref="RepeatArrayOptions.MinDistinctSymbols"/> distinct bytes, no
    /// run of <see cref="RepeatArrayOptions.MaxHomopolymer"/> equal bytes), ordered by
    /// occurrence count and capped at <see cref="RepeatArrayOptions.MaxSeeds"/>.
    /// </summary>
    public static List<(byte[] Seed, List<int> Positions)> FindSeeds(ReadOnlySpan<byte> data, RepeatArrayOptions? options = null)
    {
        var o = options ?? new RepeatArrayOptions();
        var k = o.SeedLength;
        var byWord = new Dictionary<(ulong Hi, ulong Lo), List<int>>();

        // Rolling 128-bit register: shift in one byte per step, mask off the byte that
        // leaves the window once it is full — exact keys, no hashing collisions.
        var hiMask = k >= 16 ? ulong.MaxValue : (8 * k > 64 ? (1UL << (8 * k - 64)) - 1 : 0UL);
        var loMask = 8 * k >= 64 ? ulong.MaxValue : (1UL << (8 * k)) - 1;
        ulong hi = 0, lo = 0;
        var filled = 0;
        for (var i = 0; i < data.Length; i++)
        {
            hi = (hi << 8) | (lo >> 56);
            lo = (lo << 8) | data[i];
            if (filled < k)
                filled++;
            else
                hi &= hiMask;
            lo &= loMask;
            if (filled == k)
            {
                var key = (hi, lo);
                if (!byWord.TryGetValue(key, out var positions))
                    byWord[key] = positions = [];
                positions.Add(i - k + 1);
            }
        }

        var seeds = new List<(byte[] Seed, List<int> Positions)>();
        foreach (var positions in byWord.Values)
        {
            if (positions.Count < o.MinCopies)
                continue;
            var word = data.Slice(positions[0], k).ToArray();
            if (!PassesSeedFilters(word, o))
                continue;
            seeds.Add((word, positions));
        }

        seeds.Sort((a, b) => b.Positions.Count.CompareTo(a.Positions.Count));
        if (seeds.Count > o.MaxSeeds)
            seeds.RemoveRange(o.MaxSeeds, seeds.Count - o.MaxSeeds);
        return seeds;
    }

    /// <summary>
    /// Non-overlapping window starts whose content is within <paramref name="maxMismatch"/>
    /// substitutions of <paramref name="seed"/>. After a hit the scan resumes past the
    /// matched window, so a hit can never shadow an adjacent one.
    /// </summary>
    public static List<int> LocateCopies(ReadOnlySpan<byte> data, ReadOnlySpan<byte> seed, int maxMismatch)
    {
        var positions = new List<int>();
        int k = seed.Length, i = 0;
        while (i <= data.Length - k)
        {
            var mismatches = 0;
            for (var j = 0; j < k; j++)
                if (data[i + j] != seed[j] && ++mismatches > maxMismatch)
                    break;
            if (mismatches <= maxMismatch)
            {
                positions.Add(i);
                i += k;
            }
            else
                i++;
        }
        return positions;
    }

    /// <summary>
    /// Longest chain of positions at near-constant start-to-start spacing. Every ordered
    /// pair inside the spacing band seeds a greedy walk; the walk accepts the next position
    /// within <see cref="RepeatArrayOptions.SpacingTolerance"/> of the running mean spacing
    /// (one ~2× jump tolerated as a skipped copy when
    /// <see cref="RepeatArrayOptions.AllowSkipOne"/>). Every implied single spacing must
    /// stay inside [min, max]. Ties resolve to the leftmost chain.
    /// </summary>
    public static List<int> BuildChain(List<int> positions, RepeatArrayOptions options)
    {
        var best = Array.Empty<int>();
        for (var i = 0; i < positions.Count; i++)
        {
            for (var j = i + 1; j < positions.Count; j++)
            {
                var first = positions[j] - positions[i];
                if (first < options.SpacingMin || first > options.SpacingMax)
                    continue; // positions sorted ascending → later j only grows; but keep scanning for other bands
                var chain = Walk(positions, i, j, options);
                if (chain.Length > best.Length)
                    best = chain;
            }
        }
        return [.. best];
    }

    /// <summary>
    /// Extends the repeat block outward from the seed columns while ≥
    /// <paramref name="consensusFraction"/> of copies agree on the majority byte per
    /// column. Every copy must have the candidate column in range — a copy at the window
    /// edge pins the block. Returns (leftExtension, rightExtension) in bytes.
    /// </summary>
    public static (int LeftExtend, int RightExtend) DelimitBlock(
        ReadOnlySpan<byte> data, int[] starts, int seedLength, double consensusFraction = ConsensusFraction)
    {
        var left = 0;
        while (true)
        {
            var col = new int[256];
            var allInRange = true;
            foreach (var s in starts)
            {
                var pos = s - left - 1;
                if (pos < 0)
                {
                    allInRange = false;
                    break;
                }
                col[data[pos]]++;
            }
            if (!allInRange || MajorityFraction(col, starts.Length) < consensusFraction)
                break;
            left++;
        }

        var right = 0;
        while (true)
        {
            var col = new int[256];
            var allInRange = true;
            foreach (var s in starts)
            {
                var pos = s + seedLength + right;
                if (pos >= data.Length)
                {
                    allInRange = false;
                    break;
                }
                col[data[pos]]++;
            }
            if (!allInRange || MajorityFraction(col, starts.Length) < consensusFraction)
                break;
            right++;
        }

        return (left, right);
    }

    /// <summary>
    /// Majority-vote consensus over the aligned copies (fixed starts, no indels), with
    /// per-copy mismatch counts against that consensus. Ties resolve to the smaller byte
    /// value — deterministic, though arbitrary.
    /// </summary>
    public static byte[] ConsensusOf(ReadOnlySpan<byte> data, int[] starts, int blockLength, out int[] mismatches)
    {
        var consensus = new byte[blockLength];
        mismatches = new int[starts.Length];
        var col = new int[256];
        for (var c = 0; c < blockLength; c++)
        {
            Array.Clear(col);
            for (var i = 0; i < starts.Length; i++)
                col[data[starts[i] + c]]++;
            var bestVal = 0;
            var bestCount = 0;
            for (var v = 0; v < 256; v++)
                if (col[v] > bestCount)
                {
                    bestCount = col[v];
                    bestVal = v;
                }
            consensus[c] = (byte)bestVal;
            for (var i = 0; i < starts.Length; i++)
                if (data[starts[i] + c] != bestVal)
                    mismatches[i]++;
        }
        return consensus;
    }

    /// <summary>
    /// Chain score: (copies − 1) × information content of the consensus columns relative
    /// to the window's byte composition. A fully conserved column on a flat 4-letter
    /// background contributes log2(4) = 2 bits; a column as random as the background
    /// contributes nothing.
    /// </summary>
    public static double ChainScoreOf(ReadOnlySpan<byte> data, int[] starts, int blockLength)
    {
        var background = ColumnEntropy(data);

        var total = 0.0;
        var col = new int[256];
        for (var c = 0; c < blockLength; c++)
        {
            Array.Clear(col);
            foreach (var s in starts)
                col[data[s + c]]++;
            total += Math.Max(0.0, background - EntropyOfCounts(col, starts.Length));
        }
        return (starts.Length - 1) * total;
    }

    /// <summary>
    /// Null distribution: the best chain score achievable in each of
    /// <see cref="RepeatArrayOptions.ShuffleCount"/> byte-shuffled copies of the window.
    /// Mononucleotide shuffling preserve composition but destroy arrangement — exactly the
    /// hypothesis "could this regular spacing arise from this window's content by chance".
    /// </summary>
    public static double[] NullScores(ReadOnlySpan<byte> data, RepeatArrayOptions options)
    {
        if (options.ShuffleCount <= 0)
            return [];
        var rng = new SplitMix64((ulong)options.ShuffleSeed);
        var buffer = new byte[data.Length];
        data.CopyTo(buffer);
        var scores = new double[options.ShuffleCount];
        for (var s = 0; s < options.ShuffleCount; s++)
        {
            Shuffle(buffer, rng);
            var best = 0.0;
            foreach (var c in FindCandidates(buffer, options))
                best = Math.Max(best, c.Score);
            scores[s] = best;
        }
        return scores;
    }

    // ── Pipeline internals ─────────────────────────────────────────────────────────

    private sealed record Candidate(byte[] Consensus, ArrayCopy[] Copies, int[] Spacings, int[] Starts, int BlockLength, double Score);

    private static List<Candidate> FindCandidates(ReadOnlySpan<byte> data, RepeatArrayOptions o)
    {
        var candidates = new List<Candidate>();
        foreach (var (seed, _) in FindSeeds(data, o))
        {
            var copies = LocateCopies(data, seed, o.MaxMismatch);
            if (copies.Count < o.MinCopies)
                continue;
            var chain = BuildChain(copies, o);
            if (chain.Count < o.MinCopies)
                continue;
            var chainStarts = chain.ToArray();

            var (left, right) = DelimitBlock(data, chainStarts, seed.Length);
            var starts = new int[chainStarts.Length];
            for (var i = 0; i < chainStarts.Length; i++)
                starts[i] = chainStarts[i] - left;
            var blockLength = seed.Length + left + right;

            var consensus = ConsensusOf(data, starts, blockLength, out var mismatches);
            var copyRecords = new ArrayCopy[chainStarts.Length];
            var spacings = new int[chainStarts.Length - 1];
            for (var i = 0; i < chainStarts.Length; i++)
                copyRecords[i] = new ArrayCopy(starts[i], mismatches[i]);
            for (var i = 1; i < chainStarts.Length; i++)
                spacings[i - 1] = chainStarts[i] - chainStarts[i - 1];

            candidates.Add(new Candidate(consensus, copyRecords, spacings, starts, blockLength,
                ChainScoreOf(data, starts, blockLength)));
        }
        return candidates;
    }

    /// <summary>Greedy forward walk from the pair (positions[i], positions[j]); see <see cref="BuildChain"/>.</summary>
    private static int[] Walk(List<int> positions, int i, int j, RepeatArrayOptions o)
    {
        var chain = new List<int> { positions[i], positions[j] };
        double sum = positions[j] - positions[i];
        var spacingCount = 1;
        var skipped = false;
        var current = j;

        while (true)
        {
            var mean = sum / spacingCount;
            var next = -1;
            var nextIsSkip = false;
            for (var k = current + 1; k < positions.Count; k++)
            {
                var delta = positions[k] - positions[current];
                if (delta <= mean * (1 + o.SpacingTolerance))
                {
                    if (delta >= mean * (1 - o.SpacingTolerance))
                    {
                        next = k;
                        nextIsSkip = false;
                        break;
                    }
                    continue; // sub-spacing — noise or overlapping hit, keep looking
                }
                if (delta > mean * (2 + o.SpacingTolerance))
                    break; // beyond even the skipped-copy band — nothing farther can fit
                if (o.AllowSkipOne && !skipped && delta >= mean * (2 - o.SpacingTolerance))
                {
                    next = k;
                    nextIsSkip = true;
                    break;
                }
                // Dead zone between the normal and skip bands: an off-phase intermediate
                // (a spurious mismatch hit, not a chain member) — look past it.
            }
            if (next < 0)
                break;

            var deltaImplied = positions[next] - positions[current];
            var impliedSingle = nextIsSkip ? deltaImplied / 2.0 : deltaImplied;
            if (impliedSingle < o.SpacingMin || impliedSingle > o.SpacingMax)
                break;
            if (nextIsSkip)
            {
                skipped = true;
                sum += deltaImplied;
                spacingCount += 2;
            }
            else
            {
                sum += deltaImplied;
                spacingCount++;
            }
            chain.Add(positions[next]);
            current = next;
        }
        return [.. chain];
    }

    private static bool PassesSeedFilters(byte[] word, RepeatArrayOptions o)
    {
        var distinct = new HashSet<byte>(word);
        if (distinct.Count < o.MinDistinctSymbols)
            return false;
        var run = 1;
        for (var i = 1; i < word.Length; i++)
        {
            run = word[i] == word[i - 1] ? run + 1 : 1;
            if (run > o.MaxHomopolymer)
                return false;
        }
        return true;
    }

    private static double MajorityFraction(int[] counts, int total)
    {
        var best = 0;
        foreach (var c in counts)
            if (c > best)
                best = c;
        return total == 0 ? 0.0 : (double)best / total;
    }

    private static double ColumnEntropy(ReadOnlySpan<byte> data)
    {
        var counts = new int[256];
        foreach (var b in data)
            counts[b]++;
        return EntropyOfCounts(counts, data.Length);
    }

    private static double EntropyOfCounts(int[] counts, int total)
    {
        if (total == 0)
            return 0.0;
        var entropy = 0.0;
        foreach (var c in counts)
        {
            if (c == 0)
                continue;
            var p = (double)c / total;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }

    /// <summary>
    /// Containment of the candidate copy set's covered bases inside the kept copy set's:
    /// |A∩B| / |B| where A = kept intervals, B = candidate intervals. 1.0 means the
    /// candidate adds nothing beyond what is already reported.
    /// </summary>
    private static double ContainmentFraction(int[] keptStarts, int keptLength, int[] candidateStarts, int candidateLength)
    {
        var keptArea = MergedLength(ToIntervals(keptStarts, keptLength));
        var candidateArea = MergedLength(ToIntervals(candidateStarts, candidateLength));
        if (candidateArea == 0)
            return 0.0;

        var all = ToIntervals(keptStarts, keptLength);
        all.AddRange(ToIntervals(candidateStarts, candidateLength));
        var union = MergedLength(all);

        var intersection = keptArea + candidateArea - union;
        return Math.Clamp((double)intersection / candidateArea, 0.0, 1.0);
    }

    private static List<(int Start, int End)> ToIntervals(int[] starts, int length)
    {
        var intervals = new List<(int Start, int End)>(starts.Length);
        foreach (var s in starts)
            intervals.Add((s, s + length));
        return intervals;
    }

    private static long MergedLength(List<(int Start, int End)> intervals)
    {
        if (intervals.Count == 0)
            return 0;
        intervals.Sort((x, y) => x.Start.CompareTo(y.Start));
        long total = 0;
        var lastEnd = int.MinValue;
        foreach (var (start, end) in intervals)
        {
            if (start >= lastEnd)
            {
                total += end - start;
                lastEnd = end;
            }
            else if (end > lastEnd)
            {
                total += end - lastEnd;
                lastEnd = end;
            }
        }
        return total;
    }

    private static void Shuffle(byte[] buffer, SplitMix64 rng)
    {
        for (var i = buffer.Length - 1; i > 0; i--)
        {
            var j = (int)(rng.Next() % (ulong)(i + 1));
            (buffer[i], buffer[j]) = (buffer[j], buffer[i]);
        }
    }

    /// <summary>SplitMix64 — small, fast, deterministic across runtimes (unlike <see cref="Random"/> whose algorithm is an implementation detail).</summary>
    private sealed class SplitMix64(ulong seed)
    {
        private ulong _state = seed;

        public ulong Next()
        {
            _state += 0x9E3779B97F4A7C15UL;
            var z = _state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    private static void Validate(RepeatArrayOptions o)
    {
        if (o.SeedLength < 4 || o.SeedLength > MaxSeedLength)
            throw new ArgumentOutOfRangeException(nameof(o), $"SeedLength must be 4..{MaxSeedLength}");
        if (o.MaxMismatch < 0)
            throw new ArgumentOutOfRangeException(nameof(o), "MaxMismatch must be >= 0");
        if (o.MinCopies < 2)
            throw new ArgumentOutOfRangeException(nameof(o), "MinCopies must be >= 2");
        if (o.SpacingMin < 1 || o.SpacingMin > o.SpacingMax)
            throw new ArgumentOutOfRangeException(nameof(o), "SpacingMin must be in [1, SpacingMax]");
        if (o.SpacingTolerance is < 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(o), "SpacingTolerance must be in [0, 1)");
        if (o.MaxSeeds < 1)
            throw new ArgumentOutOfRangeException(nameof(o), "MaxSeeds must be >= 1");
        if (o.ShuffleCount < 0)
            throw new ArgumentOutOfRangeException(nameof(o), "ShuffleCount must be >= 0");
    }
}
