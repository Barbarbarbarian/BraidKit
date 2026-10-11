namespace BraidKit.Core.DataSource;

public interface ISequenceService
{
    string DatabaseName { get; }

    Task<SeqSearchResult> SearchAsync(SeqSearchRequest request);

    /// <summary>
    /// Fetch a record by accession. <paramref name="options"/> may constrain the sub-region
    /// (1-based inclusive); services that cannot honor sub-region fetches throw
    /// <see cref="NotSupportedException"/> instead of silently ignoring the request.
    /// </summary>
    Task<SeqRecord?> FetchSequenceAsync(string id, FetchOptions? options = null);
}
