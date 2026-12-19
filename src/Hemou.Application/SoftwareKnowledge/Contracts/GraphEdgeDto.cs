namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record GraphEdgeDto(
    Guid Id,
    Guid FromNodeId,
    Guid ToNodeId,
    string Kind,
    string Protocol,
    string Provenance,
    double Confidence,
    GraphEvidenceLocatorDto Evidence);
