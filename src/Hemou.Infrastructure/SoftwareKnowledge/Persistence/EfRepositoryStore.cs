using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class EfRepositoryStore : IRepositoryStore, IDisposable
{
    private readonly HemouWriteDbContext _dbContext;
    private readonly List<(Repository Aggregate, CodeRepositoryEntity Entity)> _tracked = [];

    public EfRepositoryStore(HemouWriteDbContext dbContext)
    {
        _dbContext = dbContext;
        _dbContext.SavingChanges += OnSavingChanges;
    }

    public async Task<Repository?> GetByIdAsync(RepoId id, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Set<CodeRepositoryEntity>()
            .FirstOrDefaultAsync(x => x.Id == id.Value, cancellationToken);

        return entity is null ? null : TrackAndMap(entity);
    }

    public async Task<Repository?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        var trimmed = name.Trim();
        var entity = await _dbContext.Set<CodeRepositoryEntity>()
            .FirstOrDefaultAsync(x => x.Name == trimmed, cancellationToken);

        return entity is null ? null : TrackAndMap(entity);
    }

    public void Add(Repository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var entity = new CodeRepositoryEntity { Id = repository.Id.Value };
        CopyToEntity(repository, entity);
        _dbContext.Set<CodeRepositoryEntity>().Add(entity);
        _tracked.Add((repository, entity));
    }

    public void Dispose()
    {
        _dbContext.SavingChanges -= OnSavingChanges;
    }

    private Repository TrackAndMap(CodeRepositoryEntity entity)
    {
        var existing = _tracked.FirstOrDefault(x => x.Entity.Id == entity.Id);
        if (existing.Aggregate is not null)
            return existing.Aggregate;

        var acl = AccessControlList.Create(entity.AllowedPrincipals.Select(Principal.Parse));
        var aggregate = Repository.Rehydrate(
            RepoId.From(entity.Id),
            entity.Name,
            RemoteUrl.Parse(entity.RemoteUrl),
            BranchName.Parse(entity.Branch),
            entity.LastSyncedCommitSha is null ? null : CommitSha.Parse(entity.LastSyncedCommitSha),
            AclFingerprint.Parse(entity.AclHash),
            acl,
            entity.AclVersion,
            entity.UpdatedAt);

        _tracked.Add((aggregate, entity));
        return aggregate;
    }

    private void OnSavingChanges(object? sender, SavingChangesEventArgs e)
    {
        foreach (var (aggregate, entity) in _tracked)
            CopyToEntity(aggregate, entity);
    }

    private static void CopyToEntity(Repository aggregate, CodeRepositoryEntity entity)
    {
        entity.Name = aggregate.Name;
        entity.RemoteUrl = aggregate.RemoteUrl.Value;
        entity.Branch = aggregate.Branch.Value;
        entity.LastSyncedCommitSha = aggregate.LastSyncedCommitSha?.Value;
        entity.AclHash = aggregate.AclFingerprint.Value;
        entity.AllowedPrincipals = aggregate.AccessControlList.AllowedPrincipals
            .Select(p => p.ToString())
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
        entity.AclVersion = aggregate.AclVersion;
        entity.UpdatedAt = aggregate.UpdatedAtUtc;
    }
}
