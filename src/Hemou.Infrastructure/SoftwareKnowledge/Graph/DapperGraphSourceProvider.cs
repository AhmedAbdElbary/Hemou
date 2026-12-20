using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Loads graph-relevant files (contracts, manifests, configuration and source code) from the committed snapshot
/// of every live code unit, overlaid with the files changed by the current sync. Files larger than
/// <see cref="ServiceGraphOptions.MaxSourceFileBytes"/> are skipped and at most
/// <see cref="ServiceGraphOptions.MaxFilesPerSlice"/> files (ordered by path) are returned.
/// </summary>
public sealed class DapperGraphSourceProvider(
    IDbSession dbSession,
    ICodeSnapshotStore snapshotStore,
    IOptions<ServiceGraphOptions> options,
    ILogger<DapperGraphSourceProvider> logger) : IGraphSourceProvider
{
    private static readonly HashSet<string> GraphExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".yaml", ".yml", ".json", ".proto",
        ".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".py", ".go", ".java", ".kt"
    };

    public async Task<IReadOnlyList<GraphSourceFile>> LoadAsync(
        Guid repositoryId,
        string commitSha,
        IReadOnlyList<GitSyncedFile> changedFiles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changedFiles);
        if (dbSession.Connection is null || dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to load graph sources.");

        const string sql = """
            SELECT u.relative_path AS RelativePath, u.commit_sha AS CommitSha, s.blob_hash AS BlobHash,
                   s.blob_storage_key AS BlobStorageKey
            FROM software_knowledge.code_units u
            JOIN software_knowledge.code_snapshots s
              ON s.repository_id = u.repository_id
             AND s.commit_sha = u.commit_sha
             AND s.relative_path = u.relative_path
            WHERE u.repository_id = @RepositoryId
            ORDER BY u.relative_path;
            """;

        var rows = await dbSession.Connection.QueryAsync<(string RelativePath, string CommitSha, string BlobHash, string BlobStorageKey)>(
            new CommandDefinition(
                sql,
                new { RepositoryId = repositoryId },
                transaction: dbSession.Transaction,
                cancellationToken: cancellationToken));

        var limits = options.Value;
        var currentCommit = CommitSha.Parse(commitSha);
        var changedPaths = changedFiles.Select(f => f.RelativePath.Replace('\\', '/')).ToHashSet(StringComparer.Ordinal);
        var candidates = new SortedDictionary<string, Func<Task<GraphSourceFile?>>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (changedPaths.Contains(row.RelativePath) || !IsGraphCandidate(row.RelativePath))
                continue;

            var path = RelativePath.Parse(row.RelativePath);
            var fileCommit = CommitSha.Parse(row.CommitSha);
            var hash = row.BlobHash.Trim();
            var key = row.BlobStorageKey;
            candidates[path.Value] = async () =>
            {
                var content = await snapshotStore.ReadSnapshotAsync(key, cancellationToken);
                return content is null || content.Length > limits.MaxSourceFileBytes
                    ? null
                    : new GraphSourceFile(path, fileCommit, hash, content);
            };
        }

        foreach (var file in changedFiles)
        {
            if (file.ChangeKind == GitSyncFileChangeKind.Deleted || file.ContentBytes is null ||
                string.IsNullOrWhiteSpace(file.FileHash) || !IsGraphCandidate(file.RelativePath) ||
                file.ContentBytes.Length > limits.MaxSourceFileBytes)
            {
                continue;
            }

            var path = RelativePath.Parse(file.RelativePath);
            var source = new GraphSourceFile(path, currentCommit, file.FileHash, file.ContentBytes);
            candidates[path.Value] = () => Task.FromResult<GraphSourceFile?>(source);
        }

        var files = new List<GraphSourceFile>();
        foreach (var load in candidates.Values)
        {
            if (files.Count >= limits.MaxFilesPerSlice)
            {
                logger.LogWarning(
                    "Graph sources for repository {RepositoryId} truncated at {MaxFiles} files.",
                    repositoryId,
                    limits.MaxFilesPerSlice);
                break;
            }

            if (await load() is { } file)
                files.Add(file);
        }

        return files;
    }

    private static bool IsGraphCandidate(string relativePath) =>
        GraphExtensions.Contains(Path.GetExtension(relativePath));
}
