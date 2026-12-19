namespace Hemou.Application.SoftwareKnowledge.Contracts;

/// <summary>
/// Authorized neighborhood of <see cref="Start"/>. <see cref="TruncationReason"/> is one of
/// <c>depth</c>, <c>nodes</c>, <c>edges</c> or <c>timeout</c> when <see cref="Truncated"/> is true.
/// </summary>
public sealed record GraphImpactResultDto(
    GraphNodeDto Start,
    string Direction,
    int RequestedDepth,
    int AppliedDepth,
    int MaxDepth,
    IReadOnlyList<GraphNodeDto> Nodes,
    IReadOnlyList<GraphEdgeDto> Edges,
    bool Truncated,
    string? TruncationReason);
