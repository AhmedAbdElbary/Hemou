namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record GraphNodeSummaryDto(
    Guid Id,
    string CanonicalKey,
    string Kind,
    string DisplayName,
    string Provenance,
    double Confidence);
