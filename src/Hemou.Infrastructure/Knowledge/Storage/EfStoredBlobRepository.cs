using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Knowledge.Storage;

public sealed class EfStoredBlobRepository(HemouWriteDbContext dbContext) : IStoredBlobRepository
{
    public async Task<StoredBlob?> GetAsync(BlobHash hash, CancellationToken cancellationToken = default) =>
        await dbContext.Set<StoredBlob>()
            .FirstOrDefaultAsync(b => b.Id == hash, cancellationToken);

    public void Add(StoredBlob blob) =>
        dbContext.Set<StoredBlob>().Add(blob);

    public async Task<IReadOnlyList<StoredBlob>> ListUnreferencedAsync(int limit, CancellationToken cancellationToken = default) =>
        await dbContext.Set<StoredBlob>()
            .Where(b => b.ReferenceCount == 0)
            .OrderBy(b => b.UpdatedAtUtc)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public void Remove(StoredBlob blob) =>
        dbContext.Set<StoredBlob>().Remove(blob);
}
