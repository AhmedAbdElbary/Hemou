using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public interface IReranker
{
    Task<RerankOutcome> RerankAsync(
        string query,
        IReadOnlyList<RetrievalCandidate> candidates,
        int topN,
        CancellationToken cancellationToken = default);
}
