namespace Hemou.Application.Retrieval.Contracts;

/// <summary>
/// Summary of a GraphRAG expansion fused into a hybrid search. Affected services are potentially affected services
/// within the indexed snapshot visible to the caller, never a statement of exact breakage.
/// </summary>
public sealed record GraphImpactSummaryDto(
    Guid SeedNodeId,
    string SeedName,
    IReadOnlyList<string> AffectedServices,
    bool Truncated)
{
    /// <summary>Value of <see cref="HybridSearchHitDto.Source"/> for evidence hits produced from service-graph edges.</summary>
    public const string EvidenceSource = "service-graph";
}
