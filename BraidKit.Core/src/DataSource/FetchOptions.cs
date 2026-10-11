namespace BraidKit.Core.DataSource;

/// <summary>
/// Optional constraints for <see cref="ISequenceService.FetchSequenceAsync"/>.
/// <see cref="Start"/>/<see cref="Stop"/> are 1-based inclusive coordinates into the record —
/// the same convention as NCBI efetch's seq_start/seq_stop. Services that cannot honor a
/// sub-region throw <see cref="NotSupportedException"/> rather than silently returning the
/// full sequence (an ignored parameter is a lie).
/// </summary>
public sealed class FetchOptions
{
    public long? Start { get; init; }
    public long? Stop { get; init; }

    public static readonly FetchOptions Full = new();

    public bool HasRegion => Start is not null || Stop is not null;

    public override string ToString()
        => HasRegion ? $"{Start ?? 1}-{Stop?.ToString() ?? "end"}" : "full";
}
