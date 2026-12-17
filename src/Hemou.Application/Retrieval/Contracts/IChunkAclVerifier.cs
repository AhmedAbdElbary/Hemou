namespace Hemou.Application.Retrieval.Contracts;

public interface IChunkAclVerifier
{
    Task<IReadOnlySet<Guid>> FilterAuthorizedChunkIdsAsync(
        IReadOnlyCollection<Guid> chunkIds,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default);
}
