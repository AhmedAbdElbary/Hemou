namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>
/// Write port for repository-owned graph slices. Implementations replace or remove ONLY the assertions and edges
/// owned by the slice's repository, inside the caller's transaction, and skip writes carrying an ACL version older
/// than the stored slice (or not newer than a removal tombstone).
/// </summary>
public interface IServiceGraphRepository
{
    Task<GraphSliceWriteStatus> ReplaceSliceAsync(
        RepositoryGraphSlice slice,
        IReadOnlyCollection<string> allowedPrincipals,
        long aclVersion,
        CancellationToken cancellationToken = default);

    Task<GraphSliceWriteStatus> RemoveSliceAsync(
        RepoId repositoryId,
        long aclVersion,
        CancellationToken cancellationToken = default);
}