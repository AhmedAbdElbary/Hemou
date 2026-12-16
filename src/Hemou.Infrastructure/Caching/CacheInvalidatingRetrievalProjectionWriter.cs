using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;

namespace Hemou.Infrastructure.Caching;

public sealed class CacheInvalidatingRetrievalProjectionWriter(
    IRetrievalProjectionWriter inner,
    IRetrievalCache? retrievalCache = null,
    IRetrievalCacheMutationTracker? cacheMutationTracker = null) : IRetrievalProjectionWriter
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
        cacheMutationTracker?.MarkDirty("replace-chunks");
    }

    public async Task UpdateDocumentAclAsync(
        Guid documentId,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpdateDocumentAclAsync(documentId, allowedPrincipals, cancellationToken);
        cacheMutationTracker?.MarkDirty("update-acl");
    }

    public async Task UpdateRevisionStatusAsync(
        IReadOnlyCollection<Guid> documentIds,
        bool isCurrentRevision,
        string? documentType = null,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpdateRevisionStatusAsync(documentIds, isCurrentRevision, documentType, cancellationToken);
        cacheMutationTracker?.MarkDirty("update-revision");
    }

    public async Task DeleteDocumentChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.DeleteDocumentChunksAsync(documentId, cancellationToken);
        cacheMutationTracker?.MarkDirty("delete-chunks");
    }

    public async Task UpsertDocumentMetadataAsync(
        DocumentMetadataProjectionInput metadata,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.UpsertDocumentMetadataAsync(metadata, cancellationToken);
        cacheMutationTracker?.MarkDirty("upsert-metadata");
    }

    public async Task DeleteDocumentMetadataAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        retrievalCache?.InvalidateAll();
        await inner.DeleteDocumentMetadataAsync(documentId, cancellationToken);
        cacheMutationTracker?.MarkDirty("delete-metadata");
    }
}
