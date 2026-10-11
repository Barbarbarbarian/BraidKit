using System.Text.RegularExpressions;

namespace BraidKit.Core.DataSource;

/// <summary>
/// Detects Latin binomials (Genus species, e.g. "Felis catus") inside free-text queries.
/// Used by the data-source services to auto-apply organism filters when the user names
/// the organism inline instead of passing --organism. Deliberately conservative: the
/// genus must be capitalized and the species epithet lowercase, so ordinary query words
/// ("transferrin receptor", "whole genome") never match.
/// </summary>
public static partial class OrganismFilter
{
    [GeneratedRegex(@"\b([A-Z][a-z]{2,})\s([a-z]{3,})\b")]
    private static partial Regex BinomialRegex();

    /// <summary>
    /// Try to extract a Latin binomial from <paramref name="text"/>.
    /// Returns the first match, plus the text with the binomial removed.
    /// </summary>
    public static bool TryExtract(string text, out string binomial, out string remainder)
    {
        binomial = "";
        remainder = text;
        var m = BinomialRegex().Match(text);
        if (!m.Success) return false;

        binomial = m.Groups[1].Value + " " + m.Groups[2].Value;
        remainder = (text[..m.Index] + " " + text[(m.Index + m.Length)..]).Trim();
        return true;
    }

    /// <summary>Convert a binomial to an Ensembl species slug: "Felis catus" → "felis_catus".</summary>
    public static string ToEnsemblSpecies(string binomial)
        => binomial.ToLowerInvariant().Replace(' ', '_');
}
