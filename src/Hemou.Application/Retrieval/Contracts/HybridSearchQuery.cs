using Mediator;

namespace Hemou.Application.Retrieval.Contracts;

public sealed record HybridSearchQuery(
    string Query,
    IReadOnlyCollection<string> CallerPrincipals,
    RetrievalFilterDto? Filter = null,
    int? TopK = null) : IQuery<HybridSearchResult>;
