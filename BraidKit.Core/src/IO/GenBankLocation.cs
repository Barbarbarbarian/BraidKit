namespace BraidKit.Core.IO;

/// <summary>
/// One parsed GenBank feature location: 1-based inclusive coordinates on the record,
/// matching the GenBank convention used in feature tables.
/// </summary>
public readonly record struct GenBankLocation(int Start, int End, bool ReverseStrand);

/// <summary>
/// Parser for the GenBank feature location grammar. <see cref="GenBankFeature.Location"/>
/// keeps the raw string (e.g. <c>"72855..75755"</c>, <c>"complement(100..200)"</c>); this
/// turns it into coordinates for callers that need geometry — coding-repeat exclusion in
/// RepeatArrayAnalyzer, and future neighborhood tooling.
/// <para>
/// Handles the simple forms that carry a usable single interval: <c>a..b</c>,
/// <c>&lt;a..b</c>, <c>&gt;a..b</c>, <c>complement(...)</c> (nested one level), and a bare
/// point <c>a</c>. Compound locations (<c>join</c>, <c>order</c>, <c>multi..</c> spans
/// with commas) return false — callers skip such features rather than guess which
/// interval matters.
/// </para>
/// </summary>
public static class GenBankLocationParser
{
    public static bool TryParse(string? location, out GenBankLocation parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(location))
            return false;

        var s = location.Trim();
        var reverse = false;
        if (s.StartsWith("complement(", StringComparison.OrdinalIgnoreCase))
        {
            if (!s.EndsWith(')'))
                return false;
            reverse = true;
            s = s[11..^1].Trim();
        }

        // Anything still compound or malformed has no single usable interval.
        if (s.Contains('(') || s.Contains(',') || s.Contains("..."))
            return false;

        int start, end;
        var dots = s.IndexOf("..", StringComparison.Ordinal);
        if (dots < 0)
        {
            if (!TryParseBound(s, out start))
                return false;
            end = start; // point location: single-base feature
        }
        else if (!TryParseBound(s[..dots], out start) || !TryParseBound(s[(dots + 2)..], out end))
            return false;

        if (start > end || start < 1)
            return false;
        parsed = new GenBankLocation(start, end, reverse);
        return true;
    }

    /// <summary>Parses one bound of a range, tolerating the &lt;/&gt; partial-edge markers.</summary>
    private static bool TryParseBound(string bound, out int value) =>
        int.TryParse(bound.Trim().Trim('<', '>'), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out value);
}
