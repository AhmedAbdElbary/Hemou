namespace Hemou.Application.SoftwareKnowledge;

public interface IContractSnapshotBundleProvider
{
    /// <summary>
    /// Builds the immutable contract bundle for a repository commit from the committed snapshot store, overlaid
    /// with the files changed by the current sync (deleted files are excluded).
    /// </summary>
    Task<ContractSnapshotBundle> BuildAsync(
        Guid repositoryId,
        string commitSha,
        IReadOnlyList<GitSyncedFile> changedFiles,
        CancellationToken cancellationToken = default);
}