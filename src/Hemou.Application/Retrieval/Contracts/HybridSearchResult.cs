namespace Hemou.Application.Retrieval.Contracts;

public sealed record HybridSearchResult(
    IReadOnlyList<HybridSearchHitDto> Hits,
    bool UsedExactFallback,
    bool Reranked,
    bool RerankerTimedOut,
    GraphImpactSummaryDto? GraphImpact = null);
