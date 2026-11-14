using Hemou.Domain.Knowledge.Revisions;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Knowledge.Revisions;

public sealed class EfRevisionGroupRepository(HemouWriteDbContext dbContext) : IRevisionGroupRepository
{
    public async Task AcquireIdentityLockAsync(string identityKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identityKey);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({identityKey}, 0));",
            cancellationToken);
    }

    public async Task<RevisionGroup?> GetByIdentityKeyAsync(string identityKey, CancellationToken cancellationToken = default)
    {
        var normalized = new RevisionIdentityKey(identityKey);
        var local = dbContext.Set<RevisionGroup>().Local
            .FirstOrDefault(g => g.IdentityKey == normalized);
        if (local is not null)
            return local;

        return await dbContext.Set<RevisionGroup>()
            .FirstOrDefaultAsync(g => g.IdentityKey == normalized, cancellationToken);
    }

    public async Task<RevisionGroup?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<RevisionGroup>().FirstOrDefaultAsync(g => g.Id == id, cancellationToken);

    public async Task<string?> GetIdentityKeyByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<RevisionGroup>()
            .AsNoTracking()
            .Where(g => g.Id == id)
            .Select(g => g.IdentityKey.Value)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(RevisionGroup group) =>
        dbContext.Set<RevisionGroup>().Add(group);
}
