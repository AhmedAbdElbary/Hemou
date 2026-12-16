using System.Data;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Caching;

public sealed class CacheInvalidatingRetrievalProjectionWriter(
    IRetrievalProjectionWriter inner,
    IRetrievalCache? retrievalCache = null,
    IDbSession? dbSession = null,
    IRetrievalCacheEpochStore? cacheEpochStore = null) : IRetrievalProjectionWriter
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
        await AdvanceEpochAsync("replace-chunks", cancellationToken);
    }

    public async Task UpdateDocumentAclAsync(
        Guid documentId,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpdateDocumentAclAsync(documentId, allowedPrincipals, cancellationToken);
        await AdvanceEpochAsync("update-acl", cancellationToken);
    }

    public async Task UpdateRevisionStatusAsync(
        IReadOnlyCollection<Guid> documentIds,
        bool isCurrentRevision,
        string? documentType = null,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpdateRevisionStatusAsync(documentIds, isCurrentRevision, documentType, cancellationToken);
        await AdvanceEpochAsync("update-revision", cancellationToken);
    }

    public async Task DeleteDocumentChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.DeleteDocumentChunksAsync(documentId, cancellationToken);
        await AdvanceEpochAsync("delete-chunks", cancellationToken);
    }

    public async Task UpsertDocumentMetadataAsync(
        DocumentMetadataProjectionInput metadata,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpsertDocumentMetadataAsync(metadata, cancellationToken);
        await AdvanceEpochAsync("upsert-metadata", cancellationToken);
    }

    public async Task DeleteDocumentMetadataAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.DeleteDocumentMetadataAsync(documentId, cancellationToken);
        await AdvanceEpochAsync("delete-metadata", cancellationToken);
    }

    private Task AdvanceEpochAsync(string reason, CancellationToken cancellationToken)
    {
        if (cacheEpochStore is null)
            return Task.CompletedTask;

        if (dbSession?.Connection is { State: ConnectionState.Open } activeConnection &&
            dbSession.Transaction is { } activeTransaction)
        {
            return cacheEpochStore.AdvanceEpochAndNotifyAsync(
                activeConnection,
                activeTransaction,
                reason,
                cancellationToken);
        }

        return cacheEpochStore.AdvanceEpochAndNotifyAsync(reason, cancellationToken);
    }
}
