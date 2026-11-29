namespace Hemou.Application.SoftwareKnowledge;

public interface IGitSyncService
{
    Task<GitSyncResult> SyncRepositoryAsync(
        ConfiguredRepositorySpec repository,
        string? lastSyncedCommitSha,
        CancellationToken cancellationToken = default);
}
