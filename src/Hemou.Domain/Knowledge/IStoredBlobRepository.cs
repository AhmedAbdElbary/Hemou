namespace Hemou.Domain.Knowledge;

public interface IStoredBlobRepository
{
    Task<StoredBlob?> GetAsync(BlobHash hash, CancellationToken cancellationToken = default);
    void Add(StoredBlob blob);
    Task<IReadOnlyList<StoredBlob>> ListUnreferencedAsync(int limit, CancellationToken cancellationToken = default);
    void Remove(StoredBlob blob);
}
