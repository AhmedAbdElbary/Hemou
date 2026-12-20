namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record GraphNodeDto(
    Guid Id,
    string CanonicalKey,
    string Kind,
    string DisplayName,
    string Provenance,
    double Confidence,
    int Hop);
