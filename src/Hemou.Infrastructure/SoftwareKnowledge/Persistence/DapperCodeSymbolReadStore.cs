using System.Text;
using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class DapperCodeSymbolReadStore(IDbConnectionFactory connectionFactory)
    : ICodeSymbolReadStore
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    public async Task<IReadOnlyList<CodeSymbolDto>> SearchAsync(
        SearchCodeSymbolsQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.CallerPrincipals.Count == 0)
            return [];

        var limit = query.Limit <= 0 ? DefaultLimit : Math.Min(query.Limit, MaxLimit);
        var hasQuery = !string.IsNullOrWhiteSpace(query.Query);
        var queryText = query.Query?.Trim() ?? string.Empty;

        var sql = new StringBuilder(
            """
            SELECT
                s.id AS Id,
                s.code_unit_id AS CodeUnitId,
                r.name AS RepositoryName,
                u.relative_path AS RelativePath,
                s.kind AS Kind,
                s.fully_qualified_name AS FullyQualifiedName,
                s.signature AS Signature,
                s.doc_comment AS DocComment,
                s.start_line AS StartLine,
                s.end_line AS EndLine,
                u.commit_sha AS CommitSha
            FROM software_knowledge.code_symbols s
            INNER JOIN software_knowledge.code_units u ON u.id = s.code_unit_id
            INNER JOIN software_knowledge.code_repositories r ON r.id = s.repository_id
            WHERE s.allowed_principals && @CallerPrincipals
              AND r.allowed_principals && @CallerPrincipals
            """);

        if (!string.IsNullOrWhiteSpace(query.RepositoryName))
            sql.Append("\n  AND r.name = @RepositoryName");

        if (!string.IsNullOrWhiteSpace(query.Language))
            sql.Append("\n  AND LOWER(u.language) = LOWER(@Language)");

        if (!string.IsNullOrWhiteSpace(query.Kind))
            sql.Append("\n  AND LOWER(s.kind) = LOWER(@Kind)");

        if (hasQuery)
        {
            sql.Append(
                """

                  AND (
                      s.fully_qualified_name ILIKE @LikePattern
                      OR similarity(s.fully_qualified_name, @QueryText) > 0.1
                      OR to_tsvector('simple', coalesce(s.signature, '') || ' ' || coalesce(s.doc_comment, ''))
                         @@ plainto_tsquery('simple', @QueryText)
                  )
                ORDER BY
                    GREATEST(
                        similarity(s.fully_qualified_name, @QueryText),
                        ts_rank_cd(
                            to_tsvector('simple', coalesce(s.signature, '') || ' ' || coalesce(s.doc_comment, '')),
                            plainto_tsquery('simple', @QueryText)
                        )::real
                    ) DESC,
                    s.fully_qualified_name ASC
                """);
        }
        else
        {
            sql.Append("\nORDER BY r.name ASC, u.relative_path ASC, s.start_line ASC");
        }

        sql.Append("\nLIMIT @Limit;");

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<CodeSymbolRow>(new CommandDefinition(
            sql.ToString(),
            new
            {
                CallerPrincipals = query.CallerPrincipals.ToArray(),
                RepositoryName = query.RepositoryName?.Trim(),
                Language = query.Language?.Trim(),
                Kind = query.Kind?.Trim(),
                QueryText = queryText,
                LikePattern = $"%{EscapeLike(queryText)}%",
                Limit = limit
            },
            cancellationToken: cancellationToken));

        return rows
            .Select(r => new CodeSymbolDto(
                r.Id,
                r.CodeUnitId,
                r.RepositoryName,
                r.RelativePath,
                r.Kind,
                r.FullyQualifiedName,
                r.Signature,
                r.DocComment,
                r.StartLine,
                r.EndLine,
                r.CommitSha,
                $"{r.RepositoryName}/{r.RelativePath}:L{r.StartLine}-L{r.EndLine}@{r.CommitSha}"))
            .ToArray();
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
             .Replace("%", "\\%", StringComparison.Ordinal)
             .Replace("_", "\\_", StringComparison.Ordinal);

    private sealed class CodeSymbolRow
    {
        public Guid Id { get; init; }
        public Guid CodeUnitId { get; init; }
        public string RepositoryName { get; init; } = string.Empty;
        public string RelativePath { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public string FullyQualifiedName { get; init; } = string.Empty;
        public string Signature { get; init; } = string.Empty;
        public string? DocComment { get; init; }
        public int StartLine { get; init; }
        public int EndLine { get; init; }
        public string CommitSha { get; init; } = string.Empty;
    }
}
