using System.Runtime.InteropServices;

namespace Sequentia.Core;

public class LzResult<T> where T : IEquatable<T>
{
    public List<T[]> Dictionary { get; init; } = [];
    public List<int> ParseSequence { get; init; } = [];
    public int PhraseCount => Dictionary.Count - 1;
    public int ParseLength => ParseSequence.Count;
}

public class Lz77Result<T> where T : IEquatable<T>
{
    public List<(int Distance, int Length, T Next)> Tokens { get; init; } = [];
    public int TokenCount => Tokens.Count;
    public int LiteralCount => Tokens.Count(t => t.Distance == 0);
    public int MatchCount => Tokens.Count(t => t.Distance > 0);
}

public static class LzTokenizer
{
    public static LzResult<T> Parse<T>(ReadOnlySpan<T> data) where T : IEquatable<T>
    {
        var dict = new List<T[]> { Array.Empty<T>() };
        var parse = new List<int>();

        // Trie: node → (symbol → child node index)
        var trie = new List<Dictionary<T, int>> { new() };
        var nodeToDictIdx = new Dictionary<int, int> { [0] = 0 };
        var i = 0;

        while (i < data.Length)
        {
            var node = 0;
            var bestIdx = 0;
            var bestLen = 0;
            var j = i;

            // Walk trie as far as possible
            while (j < data.Length && trie[node].TryGetValue(data[j], out var child))
            {
                node = child;
                j++;
                if (nodeToDictIdx.TryGetValue(node, out var dictIdx) && j - i > bestLen)
                {
                    bestLen = j - i;
                    bestIdx = dictIdx;
                }
            }

            parse.Add(bestIdx);
            if (i + bestLen >= data.Length) break;

            var next = data[i + bestLen];
            var newPhrase = new T[bestLen + 1];
            if (bestLen > 0)
                Array.Copy(dict[bestIdx], newPhrase, bestLen);
            newPhrase[bestLen] = next;

            var newIdx = dict.Count;
            dict.Add(newPhrase);

            // Add to trie: walk from root along bestIdx's path
            var trieNode = 0;
            for (var k = 0; k < bestLen; k++)
            {
                var sym = newPhrase[k];
                if (!trie[trieNode].TryGetValue(sym, out var child))
                {
                    child = trie.Count;
                    trie[trieNode][sym] = child;
                    trie.Add(new Dictionary<T, int>());
                }
                trieNode = child;
            }
            // Add next symbol as leaf
            if (!trie[trieNode].TryGetValue(next, out var leaf))
            {
                leaf = trie.Count;
                trie[trieNode][next] = leaf;
                trie.Add(new Dictionary<T, int>());
            }
            nodeToDictIdx[leaf] = newIdx;

            i += bestLen + 1;
        }

        return new LzResult<T>
        {
            Dictionary = dict,
            ParseSequence = parse
        };
    }

    public static LzResult<byte> ParseLzw(ReadOnlySpan<byte> data)
    {
        var dict = new List<byte[]>();
        var parse = new List<int>();

        for (var b = 0; b < 256; b++)
            dict.Add([(byte)b]);

        // LZW trie: pre-populate with 256 single-byte entries
        var trie = new List<Dictionary<byte, int>> { new() };
        var nodeToDictIdx = new Dictionary<int, int>();
        for (var b = 0; b < 256; b++)
        {
            var child = trie.Count;
            trie[0][(byte)b] = child;
            trie.Add(new Dictionary<byte, int>());
            nodeToDictIdx[child] = b;
        }

        if (data.Length == 0)
            return new LzResult<byte> { Dictionary = dict, ParseSequence = parse };

        // Walk the trie incrementally: `node` is the trie node for the longest phrase matched
        // so far. Extend while the next byte continues a known phrase; otherwise emit the
        // current phrase, add (phrase + next) to the dictionary and trie, then restart from the
        // root at the current byte. This is O(n) — the previous version re-walked the whole
        // accumulated buffer on every byte (O(n²)).
        var node = trie[0][data[0]];

        for (var i = 1; i < data.Length; i++)
        {
            var next = data[i];
            if (trie[node].TryGetValue(next, out var child))
            {
                node = child;
                continue;
            }

            parse.Add(nodeToDictIdx[node]);

            // Register the new phrase (current phrase + next) in the trie and dictionary.
            var newIdx = dict.Count;
            child = trie.Count;
            trie[node][next] = child;
            trie.Add(new Dictionary<byte, int>());
            nodeToDictIdx[child] = newIdx;

            var prev = dict[nodeToDictIdx[node]];
            var phrase = new byte[prev.Length + 1];
            prev.AsSpan().CopyTo(phrase);
            phrase[^1] = next;
            dict.Add(phrase);

            node = trie[0][next];
        }
        parse.Add(nodeToDictIdx[node]);

        return new LzResult<byte>
        {
            Dictionary = dict,
            ParseSequence = parse
        };
    }

    /// <summary>
    /// LZ77 sliding-window parsing using suffix array + LCP RMQ.
    /// Computes the Longest Previous Factor (LPF) for each position,
    /// then greedily factorizes the sequence.
    /// </summary>
    public static Lz77Result<byte> ParseLz77(ReadOnlySpan<byte> data)
    {
        var n = data.Length;
        if (n == 0)
            return new Lz77Result<byte> { Tokens = [] };

        // Build SA + ISA
        var sa = SuffixArray.Build(data);
        var isa = new int[n];
        for (var i = 0; i < n; i++)
            isa[sa[i]] = i;

        // Build LCP + segment tree for O(log n) range-minimum queries
        var lcp = LcpArray.Build(data, sa);
        var segTree = BuildLcpSegTree(lcp, n);

        // Compute LPF (longest previous factor) for each position.
        // Process left-to-right in text order, maintaining active SA set
        // of already-seen positions for predecessor/successor queries.
        var lpfLen = new int[n];
        var lpfPos = new int[n];
        var active = new SortedSet<int>();

        for (var i = 0; i < n; i++)
        {
            var k = isa[i];
            var bestLen = 0;
            var bestPos = -1;

            // Predecessor in SA order
            if (k > 0)
            {
                var leftView = active.GetViewBetween(0, k - 1);
                if (leftView.Count > 0)
                {
                    var left = leftView.Max;
                    var len = QueryLcpMin(segTree, n, left + 1, k + 1);
                    if (len > bestLen && len <= n - i) { bestLen = len; bestPos = sa[left]; }
                }
            }

            // Successor in SA order
            if (k < n - 1)
            {
                var rightView = active.GetViewBetween(k + 1, n - 1);
                if (rightView.Count > 0)
                {
                    var right = rightView.Min;
                    var len = QueryLcpMin(segTree, n, k + 1, right + 1);
                    if (len > bestLen && len <= n - i) { bestLen = len; bestPos = sa[right]; }
                }
            }

            lpfLen[i] = bestLen;
            lpfPos[i] = bestPos;
            active.Add(k);
        }

        // Greedy LZ77 factorization
        var tokens = new List<(int Distance, int Length, byte Next)>();
        var pos = 0;
        while (pos < n)
        {
            var len = lpfLen[pos];
            if (len > 0)
            {
                var dist = pos - lpfPos[pos];
                pos += len;
                tokens.Add(pos < n ? (dist, len, data[pos]) : (dist, len, default));
            }
            else
            {
                tokens.Add((0, 0, data[pos]));
                pos++;
            }
        }

        return new Lz77Result<byte> { Tokens = tokens };
    }

    private static int[] BuildLcpSegTree(int[] lcp, int n)
    {
        var tree = new int[2 * n];
        for (var i = 0; i < n; i++)
            tree[n + i] = lcp[i];
        for (var i = n - 1; i > 0; i--)
            tree[i] = Math.Min(tree[2 * i], tree[2 * i + 1]);
        return tree;
    }

    private static int QueryLcpMin(int[] tree, int n, int l, int r)
    {
        var min = int.MaxValue;
        for (l += n, r += n; l < r; l >>= 1, r >>= 1)
        {
            if ((l & 1) == 1) min = Math.Min(min, tree[l++]);
            if ((r & 1) == 1) min = Math.Min(min, tree[--r]);
        }
        return min;
    }
}
