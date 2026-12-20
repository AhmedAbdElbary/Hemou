using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

/// <summary>
/// Builds the immutable contract bundle from the committed code snapshots (latest snapshot of every live code
/// unit) overlaid with the files changed by the current sync. Only contract-candidate extensions are loaded.
/// </summary>
public sealed class DapperContractSnapshotBundleProvider(IDbSession dbSession, ICodeSnapshotStore snapshotStore)
    : IContractSnapshotBundleProvider
{
    public async Task<ContractSnapshotBundle> BuildAsync(
        Guid repositoryId,
        string commitSha,
        IReadOnlyList<GitSyncedFile> changedFiles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changedFiles);
        if (dbSession.Connection is null || dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to build a contract bundle.");

        const string sql = """
            SELECT u.relative_path AS RelativePath, s.blob_hash AS BlobHash, s.blob_storage_key AS BlobStorageKey
            FROM software_knowledge.code_units u
            JOIN software_knowledge.code_snapshots s
              ON s.repository_id = u.repository_id
             AND s.commit_sha = u.commit_sha
             AND s.relative_path = u.relative_path
            WHERE u.repository_id = @RepositoryId;
            """;

        var rows = await dbSession.Connection.QueryAsync<(string RelativePath, string BlobHash, string BlobStorageKey)>(
            new CommandDefinition(
                sql,
                new { RepositoryId = repositoryId },
                transaction: dbSession.Transaction,
                cancellationToken: cancellationToken));

        var changedPaths = changedFiles.Select(f => f.RelativePath).ToHashSet(StringComparer.Ordinal);
        var files = new List<ContractSnapshotFile>();
        foreach (var row in rows)
        {
            if (changedPaths.Contains(row.RelativePath) || !ApiContractFileDetector.IsCandidatePath(row.RelativePath))
                continue;

            var content = await snapshotStore.ReadSnapshotAsync(row.BlobStorageKey, cancellationToken);
            if (content is not null)
                files.Add(new ContractSnapshotFile(row.RelativePath, row.BlobHash.Trim(), content));
        }

        foreach (var file in changedFiles)
        {
            if (file.ChangeKind == GitSyncFileChangeKind.Deleted || file.ContentBytes is null ||
                string.IsNullOrWhiteSpace(file.FileHash) || !ApiContractFileDetector.IsCandidatePath(file.RelativePath))
            {
                continue;
            }

            files.Add(new ContractSnapshotFile(file.RelativePath, file.FileHash, file.ContentBytes));
        }

        return new ContractSnapshotBundle(repositoryId, commitSha, files);
    }
}
