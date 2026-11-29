namespace Hemou.Application.SoftwareKnowledge;

public interface ICodeSnapshotStore
{
    Task<string> SaveSnapshotAsync(
        Guid repositoryId,
        string commitSha,
        string relativePath,
        string blobHash,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default);

    Task<byte[]?> ReadSnapshotAsync(
        string blobStorageKey,
        CancellationToken cancellationToken = default);
}
