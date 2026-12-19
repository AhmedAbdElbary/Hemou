namespace Hemou.Application.SoftwareKnowledge.Graph;

public interface IGraphSourceProvider
{
    /// <summary>
    /// Loads the repository's current committed files relevant to graph extraction (bounded by configured size and
    /// count limits), overlaid with the files changed by the current sync; deleted files are excluded.
    /// </summary>
    Task<IReadOnlyList<GraphSourceFile>> LoadAsync(
        Guid repositoryId,
        string commitSha,
        IReadOnlyList<GitSyncedFile> changedFiles,
        CancellationToken cancellationToken = default);
}