namespace Hemou.Domain.Retrieval;

public sealed record QueryRoutingPlan(
    IReadOnlyList<string> TargetProfiles,
    RetrievalFilter TypedFilters,
    RoutingReason Reason,
    bool UseStructuredQuery = false,
    IReadOnlyList<MetadataFilterPredicate>? StructuredPredicates = null);
