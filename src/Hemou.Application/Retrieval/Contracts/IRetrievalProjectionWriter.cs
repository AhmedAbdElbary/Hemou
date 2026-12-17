namespace Hemou.Application.Retrieval.Contracts;

public interface IRetrievalProjectionWriter
{
    Task ReplaceDocumentChunksAsync(
        Guid documentId,
        IReadOnlyList<ChunkProjectionInput> chunks,
        IReadOnlyCollection<string> allowedPrincipals,
        string profileName,
        CancellationToken cancellationToken = default);

    Task UpdateDocumentAclAsync(
        Guid documentId,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken = default);

    Task UpdateRevisionStatusAsync(
        IReadOnlyCollection<Guid> documentIds,
        bool isCurrentRevision,
        string? documentType = null,
        CancellationToken cancellationToken = default);

    Task DeleteDocumentChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task UpsertDocumentMetadataAsync(
        DocumentMetadataProjectionInput metadata,
        CancellationToken cancellationToken = default);

    Task DeleteDocumentMetadataAsync(
        Guid documentId,
        CancellationToken cancellationToken = default);
}
