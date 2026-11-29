using System.Text;
using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class DapperCodeSnapshotReadStore(
    IDbConnectionFactory connectionFactory,
    ICodeSnapshotStore snapshotStore) : ICodeSnapshotReadStore
{
    public async Task<CodeSnapshotSourceDto?> GetSourceAsync(
        GetCodeSnapshotSourceQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.CallerPrincipals.Count == 0 ||
            string.IsNullOrWhiteSpace(query.RepositoryName) ||
            string.IsNullOrWhiteSpace(query.CommitSha) ||
            IsUnsafePath(query.RelativePath))
        {
            return null;
        }

        const string sql = """
            SELECT
                r.name AS RepositoryName,
                s.relative_path AS RelativePath,
                s.commit_sha AS CommitSha,
                s.language AS Language,
                s.line_count AS LineCount,
                s.blob_storage_key AS BlobStorageKey
            FROM software_knowledge.code_snapshots s
            INNER JOIN software_knowledge.code_repositories r ON r.id = s.repository_id
            WHERE r.name = @RepositoryName
              AND s.commit_sha = @CommitSha
              AND s.relative_path = @RelativePath
              AND r.allowed_principals && @CallerPrincipals
            LIMIT 1;
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var row = await conn.QueryFirstOrDefaultAsync<SnapshotRow>(new CommandDefinition(
            sql,
            new
            {
                RepositoryName = query.RepositoryName.Trim(),
                CommitSha = query.CommitSha.Trim(),
                RelativePath = query.RelativePath.Trim(),
                CallerPrincipals = query.CallerPrincipals.ToArray()
            },
            cancellationToken: cancellationToken));

        if (row is null)
            return null;

        var bytes = await snapshotStore.ReadSnapshotAsync(row.BlobStorageKey, cancellationToken);
        if (bytes is null)
            return null;

        var content = Encoding.UTF8.GetString(bytes);
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n');
        var lineCount = row.LineCount > 0 ? row.LineCount : lines.Length;

        return new CodeSnapshotSourceDto(
            row.RepositoryName,
            row.RelativePath,
            row.CommitSha,
            row.Language,
            lineCount,
            content,
            lines);
    }

    private static bool IsUnsafePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        var trimmed = path.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('\\') || trimmed.Contains('\\') || trimmed.Contains('\0'))
            return true;

        return trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(seg => seg == ".." || seg == ".");
    }

    private sealed class SnapshotRow
    {
        public string RepositoryName { get; init; } = string.Empty;
        public string RelativePath { get; init; } = string.Empty;
        public string CommitSha { get; init; } = string.Empty;
        public string Language { get; init; } = string.Empty;
        public int LineCount { get; init; }
        public string BlobStorageKey { get; init; } = string.Empty;
    }
}
