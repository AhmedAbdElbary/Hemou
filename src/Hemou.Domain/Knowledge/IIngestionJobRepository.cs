namespace Hemou.Domain.Knowledge;

public interface IIngestionJobRepository
{
    Task<IngestionJob?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> HasActiveJobForSourceAsync(string source, CancellationToken cancellationToken = default);
    Task<IngestionJob?> TryClaimNextAsync(string workerId, TimeSpan staleTimeout, CancellationToken cancellationToken = default);
    void Add(IngestionJob job);
}
