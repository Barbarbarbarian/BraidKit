namespace BraidKit.Core.DataSource;

/// <summary>Shared URL builder for the data-source services (was duplicated across NCBI/Ensembl/UniProt).</summary>
internal static class UrlBuilder
{
    public static string Build(string baseUrl, Dictionary<string, string> queryParams)
    {
        var query = string.Join("&", queryParams.Select(kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        return $"{baseUrl}?{query}";
    }
}
