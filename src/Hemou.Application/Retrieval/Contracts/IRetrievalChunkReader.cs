namespace Hemou.Application.Retrieval.Contracts;

public interface IRetrievalChunkReader
{
    Task<IReadOnlyList<DocumentChunkDto>> ListByDocumentIdAsync(
        Guid documentId,
        CancellationToken cancellationToken = default);
}
