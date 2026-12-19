namespace Hemou.Application.SoftwareKnowledge.Contracts;

/// <summary>Edge evidence read from the snapshot at the edge's own commit; <see cref="Stale"/> when that snapshot is gone.</summary>
public sealed record GraphEdgeEvidenceDto(GraphEdgeDto Edge, string? Snippet, bool Stale);
