namespace Sequentia.Analysis;

/// <summary>
/// A discovered stem (common prefix) with its statistics.
/// </summary>
public class StemInfo<T> where T : IEquatable<T>
{
    public T[] Pattern { get; init; } = [];
    public int OccurrenceCount { get; init; }
    /// <summary>How many distinct suffixes follow this stem.</summary>
    public int DistinctSuffixes { get; init; }
}

/// <summary>
/// A discovered suffix (variable part after a stem).
/// </summary>
public class SuffixInfo<T> where T : IEquatable<T>
{
    public T[] Pattern { get; init; } = [];
    public int OccurrenceCount { get; init; }
}

/// <summary>
/// Result of stem-suffix decomposition.
/// Maps each original token index to (stem, suffix) and vice versa.
/// </summary>
public class StemSuffixResult<T> where T : IEquatable<T>
{
    public List<StemInfo<T>> Stems { get; init; } = [];
    public List<SuffixInfo<T>> Suffixes { get; init; } = [];
    /// <summary>For each input token index: (stemIndex, suffixIndex). -1 = not decomposed.</summary>
    public List<(int StemIdx, int SuffixIdx)> Decomposition { get; init; } = [];
}

/// <summary>
/// Unsupervised morphological segmentation via common-prefix discovery.
/// Given a set of "words" (e.g. BPE tokens or LZ78 phrases), finds stems
/// (common prefixes shared across multiple tokens) and suffixes (the varying
/// parts that follow each stem).
/// </summary>
public static class MorphStem
{
    /// <summary>
    /// Discover stems and suffixes from a collection of tokens.
    /// A stem is a common prefix that appears in at least minOccurrence tokens
    /// with multiple different continuations.
    /// </summary>
    public static StemSuffixResult<T> Discover<T>(
        IEnumerable<T[]> words,
        int minOccurrence = 3,
        int minStemLength = 1)
        where T : IEquatable<T>
    {
        var wordList = words as IReadOnlyList<T[]> ?? words.ToList();
        if (wordList.Count == 0)
            return new StemSuffixResult<T>
            {
                Stems = [],
                Suffixes = [],
                Decomposition = []
            };

        var arrCmp = ArrayEq<T>.Instance;

        // Phase 1: Find candidate stems by building a prefix trie.
        // Keys are actual T[] prefixes (not hashes) to avoid collisions.
        var prefixCounts = new Dictionary<T[], (int Count, HashSet<T[]> SuffixSet)>(arrCmp);
        var knownArrays = new Dictionary<int, T[]>(wordList.Count * 4); // intern by hash for reuse

        for (var w = 0; w < wordList.Count; w++)
        {
            var word = wordList[w];
            for (var len = minStemLength; len < word.Length; len++)
            {
                var prefix = GetInterned(word, 0, len, arrCmp, knownArrays);
                var suffix = GetInterned(word, len, word.Length - len, arrCmp, knownArrays);

                if (!prefixCounts.TryGetValue(prefix, out var entry))
                {
                    entry = (0, new HashSet<T[]>(arrCmp));
                    prefixCounts[prefix] = entry;
                }

                entry.SuffixSet.Add(suffix);
                prefixCounts[prefix] = (entry.Count + 1, entry.SuffixSet);
            }
        }

        // Phase 2: Select stems (prefixes with enough occurrences)
        var stems = new List<StemInfo<T>>();
        var stemLookup = new Dictionary<int, List<(T[] Pattern, int StemIdx)>>();

        foreach (var (pattern, (count, suffixes)) in prefixCounts
                     .OrderByDescending(kv => kv.Value.Count))
        {
            if (count >= minOccurrence)
            {
                var si = stems.Count;
                stems.Add(new StemInfo<T>
                {
                    Pattern = pattern,
                    OccurrenceCount = count,
                    DistinctSuffixes = suffixes.Count
                });

                var h = ComputePrefixHash(pattern);
                if (!stemLookup.TryGetValue(h, out var list))
                    stemLookup[h] = list = [];
                list.Add((pattern, si));
            }
        }

        // Phase 3: Decompose each word into (longest matching stem + suffix)
        var suffixList = new List<SuffixInfo<T>>();
        var suffixIdxByPattern = new Dictionary<T[], int>(arrCmp);
        var decomposition = new List<(int, int)>(wordList.Count);

        foreach (var word in wordList)
        {
            var bestStemIdx = -1;
            var bestStemLen = 0;

            for (var len = word.Length - 1; len >= minStemLength; len--)
            {
                var prefixHash = ComputePrefixHash(word.AsSpan(0, len));
                if (stemLookup.TryGetValue(prefixHash, out var candidates))
                {
                    foreach (var (pattern, si) in candidates)
                    {
                        if (pattern.Length == len && word.AsSpan(0, len).SequenceEqual(pattern))
                        {
                            bestStemIdx = si;
                            bestStemLen = len;
                            break;
                        }
                    }
                    if (bestStemIdx >= 0) break; // longest match found
                }
            }

            if (bestStemIdx >= 0)
            {
                var suffix = GetInterned(word, bestStemLen, word.Length - bestStemLen, arrCmp, knownArrays);
                if (!suffixIdxByPattern.TryGetValue(suffix, out var suffixIdx))
                {
                    suffixIdx = suffixList.Count;
                    suffixIdxByPattern[suffix] = suffixIdx;
                    suffixList.Add(new SuffixInfo<T> { Pattern = suffix, OccurrenceCount = 0 });
                }
                suffixList[suffixIdx] = new SuffixInfo<T>
                {
                    Pattern = suffixList[suffixIdx].Pattern,
                    OccurrenceCount = suffixList[suffixIdx].OccurrenceCount + 1
                };
                decomposition.Add((bestStemIdx, suffixIdx));
            }
            else
            {
                decomposition.Add((-1, -1));
            }
        }

        return new StemSuffixResult<T>
        {
            Stems = stems,
            Suffixes = suffixList,
            Decomposition = decomposition
        };
    }

    /// <summary>
    /// Return a T[] for data[start..(start+len)], reusing a previously allocated
    /// array if one with the same content already exists (interned by hash).
    /// </summary>
    private static T[] GetInterned<T>(
        T[] data, int start, int len,
        IEqualityComparer<T[]> comparer,
        Dictionary<int, T[]> known) where T : IEquatable<T>
    {
        if (len == 0) return [];

        var hash = ComputePrefixHash(data.AsSpan(start, len));
        if (known.TryGetValue(hash, out var existing) &&
            existing.Length == len &&
            existing.AsSpan().SequenceEqual(data.AsSpan(start, len)))
        {
            return existing;
        }

        var arr = data.AsSpan(start, len).ToArray();
        known[hash] = arr;
        return arr;
    }

    private static int ComputePrefixHash<T>(ReadOnlySpan<T> data) where T : IEquatable<T>
    {
        var hash = new HashCode();
        foreach (var item in data)
            hash.Add(item);
        return hash.ToHashCode();
    }

    /// <summary>Array equality comparer that compares T[] by value via SequenceEqual.</summary>
    private sealed class ArrayEq<T> : IEqualityComparer<T[]> where T : IEquatable<T>
    {
        public static readonly ArrayEq<T> Instance = new();

        public bool Equals(T[]? x, T[]? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x is null || y is null) return false;
            return x.AsSpan().SequenceEqual(y);
        }

        public int GetHashCode(T[] obj) => ComputePrefixHash<T>(obj);
    }
}
