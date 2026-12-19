namespace Hemou.Domain.SoftwareKnowledge.Graph;

public enum GraphEdgeKind
{
    Calls,
    Publishes,
    Consumes,
    OwnsEndpoint,
    OwnsSchema,
    UsesPayloadSchema,
    ReadsWrites
}