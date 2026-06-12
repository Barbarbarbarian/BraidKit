namespace BraidKit.Core.DataSource;

public interface ISequenceService
{
    string DatabaseName { get; }

    Task<SeqSearchResult> SearchAsync(SeqSearchRequest request);

    Task<SeqRecord?> FetchSequenceAsync(string id);
}
