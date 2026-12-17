namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record GraphImpactQuery(Guid StartNodeId, GraphTraversalDirection Direction, int Depth);
