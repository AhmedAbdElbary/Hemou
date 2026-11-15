namespace Hemou.Domain.Retrieval;

public sealed record QueryRoutingPlan(
    string TargetProfile,
    RetrievalFilter Filter,
    bool UseStructuredQuery = false);
