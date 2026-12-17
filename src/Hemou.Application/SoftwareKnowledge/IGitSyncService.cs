namespace Hemou.Application.SoftwareKnowledge;

public interface IGitSyncService
{
    Task<GitSyncResult> SyncRepositoryAsync(
        ConfiguredRepositorySpec repository,
        Guid repositoryId,
        string? lastSyncedCommitSha,
        CancellationToken cancellationToken = default);
}
