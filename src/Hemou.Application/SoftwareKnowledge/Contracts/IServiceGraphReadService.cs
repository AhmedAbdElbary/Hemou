namespace Hemou.Application.SoftwareKnowledge.Contracts;

/// <summary>
/// ACL-filtered reads over the service dependency graph. Every hop is authorized against the caller's principals;
/// nodes, names and evidence the caller cannot see are indistinguishable from nodes that do not exist.
/// </summary>
public interface IServiceGraphReadService
{
    GraphLimitsDto GetLimits();

    Task<IReadOnlyList<GraphNodeSummaryDto>> SearchNodesAsync(
        string term,
        IReadOnlyCollection<string> principals,
        int limit,
        CancellationToken cancellationToken = default);

    Task<GraphImpactResultDto?> GetImpactAsync(
        GraphImpactQuery query,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default);

    Task<GraphEdgeEvidenceDto?> GetEdgeEvidenceAsync(
        Guid edgeId,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the subset of <paramref name="edgeIds"/> whose evidence the caller may open, using exactly the
    /// <see cref="GetEdgeEvidenceAsync"/> ACL checks. Used to re-verify persisted graph-edge citations.
    /// </summary>
    Task<IReadOnlySet<Guid>> FilterAuthorizedEdgeIdsAsync(
        IReadOnlyCollection<Guid> edgeIds,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default);
}
