using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;

namespace Hemou.Infrastructure.Retrieval;

/// <summary>
/// Re-verifies persisted citations: ids are first checked as retrieval chunks, and any id that is not an authorized
/// chunk is checked as a service-graph edge through <see cref="IServiceGraphReadService"/> with the same ACLs as
/// edge evidence access. Ids authorized by neither are treated as revoked.
/// </summary>
public sealed class CompositeCitationAclVerifier(
    PostgresChunkAclVerifier chunkVerifier,
    IServiceGraphReadService? graphReadService = null) : IChunkAclVerifier
{
    public async Task<IReadOnlySet<Guid>> FilterAuthorizedChunkIdsAsync(
        IReadOnlyCollection<Guid> chunkIds,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default)
    {
        var authorized = await chunkVerifier.FilterAuthorizedChunkIdsAsync(chunkIds, callerPrincipals, cancellationToken);
        if (graphReadService is null || callerPrincipals.Count == 0)
            return authorized;

        var remaining = chunkIds.Where(id => !authorized.Contains(id)).Distinct().ToArray();
        if (remaining.Length == 0)
            return authorized;

        var edges = await graphReadService.FilterAuthorizedEdgeIdsAsync(remaining, callerPrincipals, cancellationToken);
        if (edges.Count == 0)
            return authorized;

        var combined = new HashSet<Guid>(authorized);
        combined.UnionWith(edges);
        return combined;
    }
}
