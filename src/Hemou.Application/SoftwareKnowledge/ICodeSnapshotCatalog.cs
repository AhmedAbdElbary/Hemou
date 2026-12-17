namespace Hemou.Application.SoftwareKnowledge;

public interface ICodeSnapshotCatalog
{
    Task UpsertSnapshotAsync(
        Guid repositoryId,
        string commitSha,
        string relativePath,
        string blobHash,
        string blobStorageKey,
        string language,
        int lineCount,
        CancellationToken cancellationToken = default);
}
