namespace Hemou.Domain.Knowledge;

public interface IIngestionJobRepository
{
    Task<IngestionJob?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> HasActiveJobForSourceAsync(string source, CancellationToken cancellationToken = default);
    Task<IngestionJob?> TryClaimNextAsync(string workerId, TimeSpan staleTimeout, CancellationToken cancellationToken = default);
    Task<bool> TryRenewLeaseAsync(Guid jobId, Guid leaseToken, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
    Task<bool> VerifyLeaseInTransactionAsync(Guid jobId, Guid leaseToken, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateProgressAsync(
        Guid jobId,
        Guid leaseToken,
        int discoveredDelta,
        int processedDelta,
        int skippedDelta,
        int failedDelta,
        int deletedDelta,
        int embeddingCallsDelta,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
    Task<bool> TryCompleteAsync(Guid jobId, Guid leaseToken, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
    Task<bool> TryFailAsync(Guid jobId, Guid leaseToken, string safeMessage, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
    void Add(IngestionJob job);
}
