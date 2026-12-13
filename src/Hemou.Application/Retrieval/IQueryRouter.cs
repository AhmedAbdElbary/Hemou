using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public interface IQueryRouter
{
    Task<QueryRoutingPlan> RouteAsync(
        string query,
        RetrievalFilter? filter,
        IReadOnlyCollection<string>? scopeOverride,
        CancellationToken cancellationToken = default);
}