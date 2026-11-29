namespace Hemou.Application.Retrieval.Contracts;

public interface ICodeProjectionWriter
{
    Task UpdateSourceAclAsync(
        string sourceContext,
        IReadOnlyCollection<Guid> sourceEntityIds,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken = default);

    Task DeleteSourceChunksAsync(
        string sourceContext,
        Guid sourceEntityId,
        CancellationToken cancellationToken = default);

    Task DeleteSourceChunksBatchAsync(
        string sourceContext,
        IReadOnlyCollection<Guid> sourceEntityIds,
        CancellationToken cancellationToken = default);
}
