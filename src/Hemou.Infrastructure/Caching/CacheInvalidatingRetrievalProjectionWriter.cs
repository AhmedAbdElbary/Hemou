using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;

namespace Hemou.Infrastructure.Caching;

public sealed class CacheInvalidatingRetrievalProjectionWriter(
    IRetrievalProjectionWriter inner,
    IRetrievalCache? retrievalCache = null,
    IPostgresBackplaneNotifier? backplaneNotifier = null) : IRetrievalProjectionWriter
{
    public async Task ReplaceDocumentChunksAsync(
        Guid documentId,
        IReadOnlyList<ChunkProjectionInput> chunks,
        IReadOnlyCollection<string> allowedPrincipals,
        string profileName,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.ReplaceDocumentChunksAsync(documentId, chunks, allowedPrincipals, profileName, cancellationToken);
        await NotifyEpochAsync("replace-chunks", cancellationToken);
    }

    public async Task UpdateDocumentAclAsync(
        Guid documentId,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpdateDocumentAclAsync(documentId, allowedPrincipals, cancellationToken);
        await NotifyEpochAsync("update-acl", cancellationToken);
    }

    public async Task UpdateRevisionStatusAsync(
        IReadOnlyCollection<Guid> documentIds,
        bool isCurrentRevision,
        string? documentType = null,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpdateRevisionStatusAsync(documentIds, isCurrentRevision, documentType, cancellationToken);
        await NotifyEpochAsync("update-revision", cancellationToken);
    }

    public async Task DeleteDocumentChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.DeleteDocumentChunksAsync(documentId, cancellationToken);
        await NotifyEpochAsync("delete-chunks", cancellationToken);
    }

    public async Task UpsertDocumentMetadataAsync(
        DocumentMetadataProjectionInput metadata,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpsertDocumentMetadataAsync(metadata, cancellationToken);
        await NotifyEpochAsync("upsert-metadata", cancellationToken);
    }

    public async Task DeleteDocumentMetadataAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.DeleteDocumentMetadataAsync(documentId, cancellationToken);
        await NotifyEpochAsync("delete-metadata", cancellationToken);
    }

    private Task NotifyEpochAsync(string reason, CancellationToken cancellationToken) =>
        backplaneNotifier is null
            ? Task.CompletedTask
            : backplaneNotifier.NotifyAsync(PostgresBackplaneChannels.CacheEpoch, reason, cancellationToken);
}
