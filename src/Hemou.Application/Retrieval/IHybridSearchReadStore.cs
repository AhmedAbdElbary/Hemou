namespace Hemou.Application.Retrieval;

public interface IHybridSearchReadStore
{
    Task<HybridCandidateBatch> SearchCandidatesAsync(
        HybridReadStoreRequest request,
        CancellationToken cancellationToken = default);
}
