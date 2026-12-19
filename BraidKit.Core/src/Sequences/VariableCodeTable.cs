using System.Text;

namespace BraidKit.Core.Sequences;

/// <summary>
/// A researcher-supplied genetic code table with <b>variable-length codons</b> (BK-14): entries
/// may be 2-8 bases long, and translation consumes the <b>longest matching entry</b> at each
/// position — the escape-prefix semantics a mixed 3/4-base code needs (e.g. the #30 hypothesis
/// where UCU/UCC consume an extra base to encode Proline while everything else stays triplet).
/// The tool is deliberately mechanism-neutral: the mapping is a hypothesis supplied by the
/// researcher; this class only executes it deterministically.
///
/// File format: one <c>CODON AA</c> pair per line (whitespace-separated), <c>#</c> comments,
/// blank lines ignored. U is accepted as T. Amino acids use one-letter codes; <c>*</c> = stop,
/// <c>X</c> = unknown. Codons accept only unambiguous A/C/G/T/U — a wildcard grammar on top of
/// variable lengths would make greedy matching order-dependent in ways a hypothesis file should
/// not depend on.
/// </summary>
public sealed class VariableCodeTable
{
    private readonly Dictionary<int, Dictionary<int, byte>> _byLengthDesc;

    /// <summary>Shortest entry length — the advance step when nothing matches (emit X).</summary>
    public int MinCodonLength { get; }

    public int MaxCodonLength { get; }
    public int EntryCount { get; }

    private VariableCodeTable(Dictionary<int, Dictionary<int, byte>> byLength, int entryCount)
    {
        _byLengthDesc = new(byLength.OrderByDescending(kv => kv.Key));
        MinCodonLength = _byLengthDesc.Keys.Min();
        MaxCodonLength = _byLengthDesc.Keys.Max();
        EntryCount = entryCount;
    }

    /// <summary>Parse a code file. Throws <see cref="InvalidOperationException"/> with the line
    /// number for any malformed entry — the CLI/MCP catch converts it to a friendly message.</summary>
    public static VariableCodeTable Parse(string content)
    {
        var byLength = new Dictionary<int, Dictionary<int, byte>>();
        var entryCount = 0;

        var lineNo = 0;
        foreach (var raw in content.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2)
                throw new InvalidOperationException($"code file line {lineNo}: expected \"CODON AA\", got: {raw.TrimEnd()}");

            var codon = parts[0].ToUpperInvariant().Replace('U', 'T');
            if (codon.Length is < 2 or > 8)
                throw new InvalidOperationException($"code file line {lineNo}: codon length must be 2-8, got {parts[0]}");
            var key = 0;
            foreach (var c in codon)
            {
                if (!"ACGT".Contains(c))
                    throw new InvalidOperationException($"code file line {lineNo}: codon letters must be A/C/G/T/U, got {parts[0]}");
                key = (key << 2) | c switch { 'A' => 0, 'T' => 1, 'C' => 2, _ => 3 };
            }

            var aa = ParseAa(parts[1], lineNo);

            if (!byLength.TryGetValue(codon.Length, out var bucket))
                byLength[codon.Length] = bucket = [];
            if (bucket.ContainsKey(key))
                throw new InvalidOperationException($"code file line {lineNo}: duplicate codon {parts[0]}");
            bucket[key] = aa;
            entryCount++;
        }

        if (entryCount == 0)
            throw new InvalidOperationException("code file defines no codons (need \"CODON AA\" lines)");

        return new VariableCodeTable(byLength, entryCount);
    }

    private static byte ParseAa(string token, int lineNo)
    {
        if (token == "*") return (byte)AminoAcid.Stop;
        if (token.Length == 1)
        {
            var upper = char.ToUpperInvariant(token[0]);
            if (upper == 'X') return (byte)AminoAcid.Unknown;
            if (AminoAcidHelper.FromChar(upper) != (byte)AminoAcid.Unknown || upper == 'B' || upper == 'Z' || upper == 'J')
                return AminoAcidHelper.FromChar(upper);
        }
        throw new InvalidOperationException($"code file line {lineNo}: amino acid must be a one-letter code (or * for stop), got {token}");
    }

    /// <summary>Try to match the longest entry at <paramref name="pos"/>; -1 when nothing matches.</summary>
    public int MatchLongest(ReadOnlySpan<byte> seq, int pos)
    {
        foreach (var (len, bucket) in _byLengthDesc)
        {
            if (pos + len > seq.Length) continue;
            var key = 0;
            for (var i = 0; i < len; i++)
            {
                var b = seq[pos + i];
                if (b > 3) { key = -1; break; } // ambiguous base never matches
                key = (key << 2) | b;
            }
            if (key >= 0 && bucket.TryGetValue(key, out var aa))
                return len;
        }
        return -1;
    }

    /// <summary>Translate under the longest-match grammar. Returns the protein plus the codon
    /// boundaries (start offsets, length = span end - start) so callers can report per-codon
    /// context. Unmatched positions emit X and advance by <see cref="MinCodonLength"/>.</summary>
    public (byte[] Protein, List<(int Start, int Len)> Codons) Translate(ReadOnlySpan<byte> seq, int offset)
    {
        var protein = new List<byte>();
        var codons = new List<(int Start, int Len)>();

        var pos = offset;
        while (pos < seq.Length)
        {
            var len = MatchLongest(seq, pos);
            if (len < 0)
            {
                protein.Add((byte)AminoAcid.Unknown);
                codons.Add((pos, MinCodonLength));
                pos += MinCodonLength;
                continue;
            }

            var key = 0;
            for (var i = 0; i < len; i++) key = (key << 2) | seq[pos + i];
            protein.Add(_byLengthDesc[len][key]);
            codons.Add((pos, len));
            pos += len;
        }

        return (protein.ToArray(), codons);
    }

    /// <summary>One-line summary for report headers.</summary>
    public string Describe() =>
        $"variable code: {EntryCount} codons, lengths {MinCodonLength}-{MaxCodonLength} (longest-match)";
}
