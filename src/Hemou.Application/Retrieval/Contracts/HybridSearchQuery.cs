using Mediator;

namespace Hemou.Application.Retrieval.Contracts;

public sealed record HybridSearchQuery(
    string Query,
    IReadOnlyCollection<string> CallerPrincipals,
    RetrievalFilterDto? Filter = null,
    int? TopK = null,
    string? IndexProfile = null,
    IReadOnlyList<string>? ScopeOverride = null) : IQuery<HybridSearchResult>;
