namespace Sequentia.Analysis;

public class BpeResult<T> where T : IEquatable<T>
{
    public int[] TokenIds { get; init; } = [];
    public List<T[]> Vocabulary { get; init; } = [];
}

public static class BpeTokenizer
{
    public static BpeResult<T> Tokenize<T>(ReadOnlySpan<T> data, int vocabSize,
        bool skipPadding = true, CancellationToken ct = default)
        where T : IEquatable<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(vocabSize, 2);

        // Phase 1: Build initial vocabulary (keyed by the actual symbol, not its hash,
        // so distinct symbols with colliding hash codes stay distinct token IDs)
        var vocab = new List<T[]>();
        var symbolToId = new Dictionary<T, int>();
        var ids = new List<int>();

        for (var i = 0; i < data.Length; i++)
        {
            var sym = data[i];
            if (!symbolToId.TryGetValue(sym!, out var id))
            {
                id = vocab.Count;
                vocab.Add([sym]);
                symbolToId[sym!] = id;
            }
            ids.Add(id);
        }

        var n = ids.Count;
        if (n < 2)
            return new BpeResult<T> { TokenIds = ids.ToArray(), Vocabulary = vocab };

        // Phase 2: Doubly-linked list arrays + initial pair counts (one pass)
        var token = new int[n];       // token id at each position
        var next = new int[n];        // index of next alive position, -1 if none
        var prev = new int[n];        // index of previous alive position, -1 if none
        var alive = new bool[n];
        var pairCounts = new Dictionary<(int, int), long>();

        for (var i = 0; i < n; i++)
        {
            token[i] = ids[i];
            alive[i] = true;
            next[i] = i + 1 < n ? i + 1 : -1;
            prev[i] = i - 1;

            if (i < n - 1)
            {
                var p = (ids[i], ids[i + 1]);
                pairCounts.TryGetValue(p, out var c);
                pairCounts[p] = c + 1;
            }
        }

        // Phase 3: Iterative merging with incremental pair count updates
        for (var iter = vocab.Count; iter < vocabSize; iter++)
        {
            ct.ThrowIfCancellationRequested();

            // Find most frequent valid pair
            long maxFreq = 0;
            (int, int) bestPair = default;
            foreach (var (pair, freq) in pairCounts)
            {
                if (freq <= maxFreq) continue;
                if (skipPadding && IsAllSameValue(vocab[pair.Item1], vocab[pair.Item2]))
                    continue;
                maxFreq = freq;
                bestPair = pair;
            }
            if (maxFreq == 0) break;

            // Create merged token
            var newId = vocab.Count;
            var left = vocab[bestPair.Item1];
            var right = vocab[bestPair.Item2];
            var merged = new T[left.Length + right.Length];
            Array.Copy(left, 0, merged, 0, left.Length);
            Array.Copy(right, 0, merged, left.Length, right.Length);
            vocab.Add(merged);

            // Collect all merge positions (left-to-right, non-overlapping)
            var mergePositions = new List<int>();
            for (var i = 0; i < n; i++)
            {
                if (!alive[i]) continue;
                var ni = next[i];
                if (ni >= 0 && token[i] == bestPair.Item1 && token[ni] == bestPair.Item2)
                    mergePositions.Add(i);
            }

            // Apply each merge with incremental count updates
            foreach (var aPos in mergePositions)
            {
                if (!alive[aPos]) continue;               // absorbed by earlier merge
                var bPos = next[aPos];
                if (bPos < 0 || !alive[bPos]) continue;
                if (token[aPos] != bestPair.Item1 || token[bPos] != bestPair.Item2) continue;

                var xPos = prev[aPos];  // left neighbor, -1 if none
                var yPos = next[bPos];  // right neighbor, -1 if none

                // Remove old pairs (before state change)
                if (xPos >= 0) Dec(token[xPos], token[aPos]);
                Dec(bestPair.Item1, bestPair.Item2);
                if (yPos >= 0) Dec(token[bPos], token[yPos]);

                // Apply merge: replace (A,B) with C, mark B as dead
                token[aPos] = newId;
                alive[bPos] = false;
                next[aPos] = yPos;
                if (yPos >= 0) prev[yPos] = aPos;

                // Add new pairs (after state change)
                if (xPos >= 0) Inc(token[xPos], newId);
                if (yPos >= 0) Inc(newId, token[yPos]);
            }
        }

        // Compact alive tokens
        var resultIds = new List<int>(n);
        for (var i = 0; i < n; i++)
            if (alive[i])
                resultIds.Add(token[i]);

        return new BpeResult<T>
        {
            TokenIds = resultIds.ToArray(),
            Vocabulary = vocab
        };

        // Local helpers that capture pairCounts
        void Dec(int a, int b)
        {
            var p = (a, b);
            if (!pairCounts.TryGetValue(p, out var c)) return;
            if (c == 1) pairCounts.Remove(p);
            else pairCounts[p] = c - 1;
        }

        void Inc(int a, int b)
        {
            var p = (a, b);
            pairCounts.TryGetValue(p, out var c);
            pairCounts[p] = c + 1;
        }
    }

    private static bool IsAllSameValue<T>(T[] a, T[] b) where T : IEquatable<T>
    {
        var first = a[0];
        for (var i = 0; i < a.Length; i++)
            if (!a[i].Equals(first)) return false;
        for (var i = 0; i < b.Length; i++)
            if (!b[i].Equals(first)) return false;
        return true;
    }
}
