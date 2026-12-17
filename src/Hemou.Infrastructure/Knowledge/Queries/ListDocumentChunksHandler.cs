using Dapper;
using Hemou.Application.Knowledge.Queries;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Persistence;
using Mediator;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class ListDocumentChunksHandler(
    IDbConnectionFactory connectionFactory,
    IRetrievalChunkReader chunkReader)
    : IQueryHandler<ListDocumentChunksQuery, IReadOnlyList<DocumentChunkDto>?>
{
    public async ValueTask<IReadOnlyList<DocumentChunkDto>?> Handle(
        ListDocumentChunksQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
            return null;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var authorized = await conn.ExecuteScalarAsync<bool>(
            """
            SELECT EXISTS(
                SELECT 1
                FROM knowledge.documents
                WHERE id = @id
                  AND status <> 'Deleted'
                  AND allowed_principals && @principals
            );
            """,
            new { id = query.DocumentId, principals = query.CallerPrincipals.ToArray() });

        if (!authorized)
            return null;

        return await chunkReader.ListByDocumentIdAsync(query.DocumentId, cancellationToken);
    }
}
