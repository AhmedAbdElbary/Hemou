using Hemou.Application.Retrieval.Contracts;

namespace Hemou.Application.Retrieval;

public sealed record GraphRagExpansion(
    Guid SeedNodeId,
    string SeedDisplayName,
    IReadOnlyList<string> AffectedServices,
    bool Truncated,
    IReadOnlyList<HybridSearchHitDto> EvidenceHits);
