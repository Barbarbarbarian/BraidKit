namespace BraidKit.Core.DataSource;

/// <summary>
/// NCBI BLAST job status. <see cref="Waiting"/> and <see cref="Ready"/> are normal; the other two
/// are terminal — the RID should be discarded.
/// </summary>
public enum BlastStatus
{
    /// <summary>Still computing; poll again later (no sooner than 60s per NCBI policy).</summary>
    Waiting,

    /// <summary>Results are ready; call <c>FetchAsync</c>.</summary>
    Ready,

    /// <summary>RID unknown/expired (polling a fresh RID before it propagates, or RID has aged out).</summary>
    Unknown,

    /// <summary>The search failed; resubmit.</summary>
    Failed,
}
