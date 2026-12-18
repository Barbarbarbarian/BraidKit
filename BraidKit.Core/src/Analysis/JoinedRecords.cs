using BraidKit.Core.Sequences;

namespace BraidKit.Core.Analysis;

/// <summary>
/// Virtual concatenation of multi-record inputs (draft-genome contigs and friends) with long N
/// spacers, plus the coordinate map back to (source record, 1-based local position). Shared by
/// analyzers whose questions span records (<c>repeats --join</c>, <c>dot-plot --join</c>).
///
/// The spacer breaks accidental boundary-spanning matches — the last bases of contig A followed
/// by the first of contig B are adjacent in the join but are not a real biological repeat. Two
/// artifacts come with the construction, and consumers must filter both: N-vs-N matching makes
/// each spacer a perfect repeat family (<see cref="TouchesSpacer"/>), and windows lying in
/// spacers compare as perfect matches. Cross-contig hits that merely touch a spacer edge are
/// dropped with them — the price of the construction, and the reason the spacer is long (150N):
/// real repeats have room to live wholly inside their contigs.
/// </summary>
public sealed class JoinedRecords
{
    public const int DefaultSpacerLength = 150;

    public byte[] Sequence { get; }
    public IReadOnlyList<SequenceRecord> Sources { get; }
    public int SpacerLength { get; }

    // Per source record: half-open [Start, End) interval in joined 0-based coordinates.
    private readonly (int Start, int End)[] _intervals;
    private readonly bool[] _isSpacer;

    private JoinedRecords(byte[] sequence, IReadOnlyList<SequenceRecord> sources,
        int spacerLength, (int Start, int End)[] intervals, bool[] isSpacer)
    {
        Sequence = sequence;
        Sources = sources;
        SpacerLength = spacerLength;
        _intervals = intervals;
        _isSpacer = isSpacer;
    }

    /// <summary>
    /// Concatenate <paramref name="records"/> with <paramref name="spacerLength"/> Ns between
    /// consecutive records. Nucleotide inputs only — against protein an N spacer is an Asn run,
    /// which would silently poison every match the join is meant to surface.
    /// </summary>
    public static JoinedRecords Join(IReadOnlyList<SequenceRecord> records, int spacerLength = DefaultSpacerLength)
    {
        if (records.Count == 0) throw new InvalidOperationException("No records to join.");
        if (records.Any(r => r.Type == SequenceType.Protein))
            throw new InvalidOperationException(
                "Join mode is for nucleotide assemblies (multi-contig FASTA); protein records have no N-spacer semantics.");

        var intervals = new (int Start, int End)[records.Count];
        var total = records.Sum(r => r.Length) + Math.Max(0, records.Count - 1) * spacerLength;
        var seq = new byte[total];
        var isSpacer = new bool[total];
        var nCode = (byte)Nucleotide.N;

        var offset = 0;
        for (var i = 0; i < records.Count; i++)
        {
            var data = records[i].Sequence;
            data.CopyTo(seq, offset);
            intervals[i] = (offset, offset + data.Length);
            offset += data.Length;

            if (i < records.Count - 1)
            {
                for (var k = 0; k < spacerLength; k++)
                {
                    seq[offset] = nCode;
                    isSpacer[offset] = true;
                    offset++;
                }
            }
        }

        return new JoinedRecords(seq, records, spacerLength, intervals, isSpacer);
    }

    /// <summary>True when any position of the 0-based half-open interval [start, start+length) is spacer.</summary>
    public bool TouchesSpacer(int start, int length)
    {
        var end = Math.Min(start + length, _isSpacer.Length);
        for (var i = Math.Max(0, start); i < end; i++)
            if (_isSpacer[i]) return true;
        return false;
    }

    /// <summary>
    /// Map a joined 0-based position to its source record's display name (first header word) and
    /// 1-based local position. Returns null for spacer positions.
    /// </summary>
    public (string Name, int Local1)? Locate(int joinedPos)
    {
        for (var i = 0; i < _intervals.Length; i++)
        {
            if (joinedPos < _intervals[i].End)
            {
                if (joinedPos < _intervals[i].Start) return null; // spacer
                return (DisplayName(i), joinedPos - _intervals[i].Start + 1);
            }
        }
        return null;
    }

    /// <summary>
    /// Format a joined-coordinate span [start, start+length) as <c>name:local1-local2</c> (or
    /// <c>name:local1</c> for single positions); returns a spacer marker when the span is
    /// entirely spacer.
    /// </summary>
    public string FormatSpan(int start, int length)
    {
        var begin = Locate(start);
        var last = Locate(start + length - 1);
        if (begin is null || last is null) return "(spacer)";
        if (length == 1) return $"{begin.Value.Name}:{begin.Value.Local1}";
        return $"{begin.Value.Name}:{begin.Value.Local1}-{last.Value.Name}:{last.Value.Local1}";
    }

    private string DisplayName(int index)
    {
        var header = Sources[index].Header;
        var word = header?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return word is { Length: > 0 } ? word : $"record{index + 1}";
    }
}
