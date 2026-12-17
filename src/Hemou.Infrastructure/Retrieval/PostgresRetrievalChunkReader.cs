using Dapper;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Retrieval;

public sealed class PostgresRetrievalChunkReader(IDbConnectionFactory connectionFactory) : IRetrievalChunkReader
{
    public async Task<IReadOnlyList<DocumentChunkDto>> ListByDocumentIdAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<DocumentChunkRow>(
            """
            SELECT id AS Id,
                   ordinal AS Ordinal,
                   content AS Content,
                   locator::text AS LocatorJson,
                   document_type AS DocumentType,
                   is_current_revision AS IsCurrentRevision,
                   token_count AS TokenCount,
                   created_at AS CreatedAtUtc
            FROM retrieval.chunks
            WHERE document_id = @documentId
            ORDER BY ordinal ASC;
            """,
            new { documentId });

        return rows
            .Select(r => new DocumentChunkDto(
                r.Id,
                r.Ordinal,
                r.Content,
                r.LocatorJson,
                r.DocumentType,
                r.IsCurrentRevision,
                r.TokenCount,
                new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc))))
            .ToArray();
    }
}
