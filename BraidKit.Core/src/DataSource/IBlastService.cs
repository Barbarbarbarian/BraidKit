namespace BraidKit.Core.DataSource;

/// <summary>
/// Asynchronous NCBI BLAST job model. Unlike <see cref="ISequenceService"/> (which is synchronous
/// "search/fetch by id"), BLAST is a submit → poll → fetch workflow keyed by an RID string.
/// The RID is the caller's state — this service stays stateless so a CLI or AI Agent can
/// <c>submit</c> in one call and <c>fetch</c> in a later one (even a later process).
/// </summary>
public interface IBlastService
{
    /// <summary>Submit a BLAST search; returns the RID to poll. Caller owns the polling cadence.</summary>
    Task<string> SubmitAsync(BlastRequest request, CancellationToken ct = default);

    /// <summary>Check whether an RID's results are ready.</summary>
    Task<BlastStatus> GetStatusAsync(string rid, CancellationToken ct = default);

    /// <summary>Fetch the formatted report for a READY RID. Caller must ensure <see cref="BlastStatus.Ready"/>.</summary>
    Task<string> FetchAsync(string rid, CancellationToken ct = default);
}
