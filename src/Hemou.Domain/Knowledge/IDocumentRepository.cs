namespace Hemou.Domain.Knowledge;

public interface IDocumentRepository
{
    Task<Document?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Document?> GetBySourceAndExternalIdAsync(string source, string externalId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Document>> ListBySourceAsync(string source, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Document>> ListByRevisionGroupAsync(Guid revisionGroupId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Document>> ListChildrenAsync(Guid parentDocumentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Document>> ListForReprocessAsync(string? source, bool onlyOutdated, CancellationToken cancellationToken = default);
    Task<Document> ReloadFreshAsync(Document document, CancellationToken cancellationToken = default);
    void Add(Document document);
    void Remove(Document document);
}
