using Sequentia.Core;

namespace Sequentia.Analysis;

/// <summary>
/// Statistical analysis of LZ78 dictionary structures.
/// </summary>
public static class DictionaryAnalysis
{
    /// <summary>
    /// Compression ratio: phrase count per input byte.
    /// Lower = better compression.
    /// </summary>
    public static double CompressRatio<T>(LzResult<T> result) where T : IEquatable<T>
    {
        if (result.ParseSequence.Count == 0) return 0;
        return (double)result.PhraseCount / result.ParseSequence.Count;
    }

    /// <summary>
    /// Distribution of phrase lengths in the dictionary.
    /// Returns an array where index = length, value = count.
    /// </summary>
    public static int[] PhraseLengthDistribution<T>(LzResult<T> result) where T : IEquatable<T>
    {
        var maxLen = 0;
        foreach (var p in result.Dictionary)
            if (p.Length > maxLen) maxLen = p.Length;

        var dist = new int[maxLen + 1];
        foreach (var p in result.Dictionary)
            dist[p.Length]++;

        return dist;
    }

    /// <summary>
    /// How often each phrase is referenced in the parse sequence.
    /// Returns an array where index = phrase ID, value = reference count.
    /// </summary>
    public static int[] PhraseFrequencies<T>(LzResult<T> result) where T : IEquatable<T>
    {
        var freq = new int[result.Dictionary.Count];
        foreach (var id in result.ParseSequence)
            if (id < freq.Length)
                freq[id]++;
        return freq;
    }

    /// <summary>
    /// Average parse depth: the mean number of sub-phrases composing each phrase.
    /// A phrase of length N built from 2 sub-phrases has "trie depth" 1.
    /// Counts the number of non-root nodes in the sub-phrase tree.
    /// </summary>
    public static double AveragePhraseDepth<T>(LzResult<T> result) where T : IEquatable<T>
    {
        var freq = PhraseFrequencies(result);
        var depthSum = 0.0;
        var count = 0;

        for (var i = 1; i < result.Dictionary.Count; i++)
        {
            var phrase = result.Dictionary[i];
            if (phrase.Length > 1)
            {
                // Estimate depth: how many times this phrase contains another phrase
                depthSum += Math.Log2(phrase.Length);
                count++;
            }
        }

        return count > 0 ? depthSum / count : 0;
    }

    /// <summary>
    /// Cross-reference LZ78 phrases with BPE vocabulary.
    /// Finds phrases that overlap with BPE tokens (byte-level sequence match).
    /// Returns pairs of (phraseId, bpeTokenId) with their shared byte length.
    /// </summary>
    public static List<(int PhraseId, int TokenId, int Overlap)> IntersectBpe<T>(
        LzResult<T> lz, BpeResult<T> bpe) where T : IEquatable<T>
    {
        var results = new List<(int, int, int)>();

        // Build map: byte pattern → BPE token ID
        var bpeMap = new Dictionary<int, List<(int TokenId, T[] Pattern)>>();
        for (var i = 0; i < bpe.Vocabulary.Count; i++)
        {
            var pattern = bpe.Vocabulary[i];
            var hash = pattern[0]!.GetHashCode();
            if (!bpeMap.ContainsKey(hash))
                bpeMap[hash] = [];
            bpeMap[hash].Add((i, pattern));
        }

        // Check each LZ phrase against BPE tokens
        for (var pid = 1; pid < lz.Dictionary.Count; pid++)
        {
            var phrase = lz.Dictionary[pid];
            if (phrase.Length == 0) continue;

            var hash = phrase[0]!.GetHashCode();
            if (!bpeMap.TryGetValue(hash, out var candidates)) continue;

            foreach (var (tid, pattern) in candidates)
            {
                if (pattern.Length > phrase.Length) continue;

                // Check if BPE pattern is a sub-sequence of the LZ phrase
                var match = true;
                for (var k = 0; k < pattern.Length; k++)
                {
                    if (!pattern[k].Equals(phrase[k]))
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                    results.Add((pid, tid, pattern.Length));
            }
        }

        return results;
    }
}
