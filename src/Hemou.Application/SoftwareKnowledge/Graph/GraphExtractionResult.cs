using Hemou.Domain.SoftwareKnowledge.Graph;

namespace Hemou.Application.SoftwareKnowledge.Graph;

public sealed record GraphExtractionResult(IReadOnlyList<NodeAssertion> Assertions, IReadOnlyList<GraphEdge> Edges)
{
    public static GraphExtractionResult Empty { get; } = new([], []);
}