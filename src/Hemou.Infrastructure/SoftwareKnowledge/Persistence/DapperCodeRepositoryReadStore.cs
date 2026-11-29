using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class DapperCodeRepositoryReadStore(IDbConnectionFactory connectionFactory)
    : ICodeRepositoryReadStore
{
    public async Task<IReadOnlyList<CodeRepositoryDto>> ListAsync(
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default)
    {
        if (callerPrincipals.Count == 0)
            return [];

        const string sql = """
            SELECT
                id AS Id,
                name AS Name,
                remote_url AS RemoteUrl,
                branch AS Branch,
                last_synced_commit_sha AS LastSyncedCommitSha,
                allowed_principals AS AllowedPrincipals,
                updated_at AS UpdatedAtUtc
            FROM software_knowledge.code_repositories
            WHERE allowed_principals && @CallerPrincipals
            ORDER BY name ASC;
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<CodeRepositoryRow>(new CommandDefinition(
            sql,
            new { CallerPrincipals = callerPrincipals.ToArray() },
            cancellationToken: cancellationToken));

        return rows
            .Select(r => new CodeRepositoryDto(
                r.Id,
                r.Name,
                r.RemoteUrl,
                r.Branch,
                r.LastSyncedCommitSha,
                r.AllowedPrincipals,
                r.UpdatedAtUtc))
            .ToArray();
    }

    private sealed class CodeRepositoryRow
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string RemoteUrl { get; init; } = string.Empty;
        public string Branch { get; init; } = string.Empty;
        public string? LastSyncedCommitSha { get; init; }
        public string[] AllowedPrincipals { get; init; } = [];
        public DateTimeOffset UpdatedAtUtc { get; init; }
    }
}
