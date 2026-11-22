namespace Hemou.Domain.Knowledge.Revisions;

public interface IRevisionGroupRepository
{
    Task AcquireIdentityLockAsync(string identityKey, CancellationToken cancellationToken = default);

    Task<RevisionGroup?> GetByIdentityKeyAsync(string identityKey, CancellationToken cancellationToken = default);

    Task<RevisionGroup?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<string?> GetIdentityKeyByIdAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(RevisionGroup group);
}
