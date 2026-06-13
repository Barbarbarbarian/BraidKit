namespace Sequentia.Analysis;

/// <summary>
/// A token with its positional distribution across sequences.
/// Low PositionEntropy = highly position-specific (appears at a stereotyped location).
/// </summary>
public class PositionalToken<T> where T : IEquatable<T>
{
    public T[] Token { get; init; } = [];
    public int Occurrences { get; init; }
    public int SequencesPresent { get; init; }    // how many input sequences contain this token
    /// <summary>Normalized position histogram (bins = 10 segments from start to end).</summary>
    public double[] PositionHistogram { get; init; } = [];
    /// <summary>Entropy of the position distribution. Lower = more position-specific.</summary>
    public double PositionEntropy { get; init; }
    /// <summary>Preferred position (0.0 = very beginning, 1.0 = very end).</summary>
    public double PreferredPosition { get; init; }
}

/// <summary>
/// Result of position grammar analysis.
/// </summary>
public class PositionProfile<T> where T : IEquatable<T>
{
    /// <summary>Tokens sorted by position specificity (lowest entropy first).</summary>
    public List<PositionalToken<T>> Tokens { get; init; } = [];
    /// <summary>Total number of input sequences analyzed.</summary>
    public int SequenceCount { get; init; }
    /// <summary>Global entropy per position bin (lower = more stereotyped position).</summary>
    public double[] GlobalPositionEntropy { get; init; } = [];
}

/// <summary>
/// Position grammar analysis: discover where in a sequence each token tends to appear.
/// Given multiple aligned token sequences (e.g. BPE-tokenized data split into
/// logical units), computes per-token positional distributions and identifies
/// position-specific tokens (low-position-entropy = stereotyped location).
///
/// In binary analysis, this can discover that certain instruction patterns always
/// appear at function prologue/epilogue positions, or that specific BPE tokens
/// appear at record boundaries.
/// </summary>
public static class PositionGrammar
{
    /// <summary>
    /// Analyze positional patterns across token sequences.
    /// Each sequence is normalized to [0,1] range regardless of its absolute length.
    /// </summary>
    /// <param name="sequences">Collection of token sequences (e.g. BPE-tokenized chunks).</param>
    /// <param name="bins">Number of positional bins for the histogram.</param>
    public static PositionProfile<T> Analyze<T>(
        IEnumerable<T[]> sequences,
        int bins = 10) where T : IEquatable<T>
    {
        var seqList = sequences as IReadOnlyList<T[]> ?? sequences.ToList();
        if (seqList.Count == 0)
            return new PositionProfile<T>
            {
                Tokens = [],
                SequenceCount = 0,
                GlobalPositionEntropy = []
            };

        // Phase 1: Collect per-token position histograms
        var tokenData = new Dictionary<T, (int Count, double[] Histogram, HashSet<int> SeqSet, T[] Pattern)>();

        for (var s = 0; s < seqList.Count; s++)
        {
            var seq = seqList[s];
            if (seq.Length == 0) continue;

            for (var i = 0; i < seq.Length; i++)
            {
                var token = seq[i];
                if (token is null) continue;

                if (!tokenData.TryGetValue(token, out var data))
                    data = (0, new double[bins], new HashSet<int>(), new[] { token });

                var relPos = seq.Length > 1
                    ? (double)i / (seq.Length - 1)
                    : 0;
                var bin = Math.Min((int)(relPos * bins), bins - 1);
                data.Histogram[bin]++;
                data.SeqSet.Add(s);
                tokenData[token] = (data.Count + 1, data.Histogram, data.SeqSet, data.Pattern);
            }
        }

        // Phase 2: Build PositionalToken list
        var tokens = new List<PositionalToken<T>>();
        foreach (var (count, histogram, seqSet, pattern) in tokenData.Values)
        {
            var total = histogram.Sum();

            // Normalize histogram
            var normalized = new double[bins];
            for (var i = 0; i < bins; i++)
                normalized[i] = histogram[i] / total;

            // Compute position entropy
            var posEntropy = 0.0;
            foreach (var p in normalized)
                if (p > 0)
                    posEntropy -= p * Math.Log2(p);

            var preferredPos = 0.0;
            for (var i = 0; i < bins; i++)
                preferredPos += normalized[i] * (i + 0.5) / bins;

            tokens.Add(new PositionalToken<T>
            {
                Token = pattern,
                Occurrences = count,
                SequencesPresent = seqSet.Count,
                PositionHistogram = normalized,
                PositionEntropy = posEntropy,
                PreferredPosition = preferredPos
            });
        }

        // Sort by position entropy (most position-specific first)
        tokens.Sort((a, b) => a.PositionEntropy.CompareTo(b.PositionEntropy));

        // Phase 3: Global position entropy per bin
        var globalEntropy = new double[bins];
        for (var bin = 0; bin < bins; bin++)
        {
            var binTokens = new Dictionary<T, int>();
            foreach (var (_, (_, hist, _, pattern)) in tokenData)
            {
                var count = (int)histogramAt(hist, bin);
                if (count > 0 && pattern[0] is { } tok)
                {
                    binTokens.TryGetValue(tok, out var c);
                    binTokens[tok] = c + (int)count;
                }
            }
            var binTotal = binTokens.Values.Sum();
            if (binTotal == 0) continue;
            globalEntropy[bin] = 0;
            foreach (var c in binTokens.Values)
            {
                var p = c / binTotal;
                globalEntropy[bin] -= p * Math.Log2(p);
            }
        }

        return new PositionProfile<T>
        {
            Tokens = tokens,
            SequenceCount = seqList.Count,
            GlobalPositionEntropy = globalEntropy
        };
    }

    private static double histogramAt(double[] hist, int bin)
        => bin >= 0 && bin < hist.Length ? hist[bin] : 0;
}
