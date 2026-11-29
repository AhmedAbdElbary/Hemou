using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class DapperCodeSnapshotCatalog(IDbSession dbSession) : ICodeSnapshotCatalog
{
    public async Task UpsertSnapshotAsync(
        Guid repositoryId,
        string commitSha,
        string relativePath,
        string blobHash,
        string blobStorageKey,
        string language,
        int lineCount,
        CancellationToken cancellationToken = default)
    {
        if (dbSession.Connection is null || dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to catalog code snapshots.");

        const string sql = """
            INSERT INTO software_knowledge.code_snapshots
                (repository_id, commit_sha, relative_path, blob_hash, blob_storage_key, language, line_count)
            VALUES
                (@RepositoryId, @CommitSha, @RelativePath, @BlobHash, @BlobStorageKey, @Language, @LineCount)
            ON CONFLICT (repository_id, commit_sha, relative_path) DO UPDATE SET
                blob_hash = EXCLUDED.blob_hash,
                blob_storage_key = EXCLUDED.blob_storage_key,
                language = EXCLUDED.language,
                line_count = EXCLUDED.line_count;
            """;

        await dbSession.Connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                RepositoryId = repositoryId,
                CommitSha = commitSha,
                RelativePath = relativePath,
                BlobHash = blobHash,
                BlobStorageKey = blobStorageKey,
                Language = language,
                LineCount = lineCount
            },
            transaction: dbSession.Transaction,
            cancellationToken: cancellationToken));
    }
}
