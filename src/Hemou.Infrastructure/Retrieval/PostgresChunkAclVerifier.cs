using Hemou.Application.Retrieval.Contracts;
using Npgsql;
using NpgsqlTypes;

namespace Hemou.Infrastructure.Retrieval;

public sealed class PostgresChunkAclVerifier(NpgsqlDataSource dataSource) : IChunkAclVerifier
{
    public async Task<IReadOnlySet<Guid>> FilterAuthorizedChunkIdsAsync(
        IReadOnlyCollection<Guid> chunkIds,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default)
    {
        if (chunkIds.Count == 0 || callerPrincipals.Count == 0)
            return new HashSet<Guid>();

        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT c.id
            FROM retrieval.chunks c
            LEFT JOIN retrieval.document_metadata m ON m.document_id = c.document_id
            WHERE c.id = ANY(@chunk_ids)
              AND c.allowed_principals && @principals
              AND (m.document_id IS NULL OR m.allowed_principals && @principals);
            """,
            conn);

        cmd.Parameters.Add(new NpgsqlParameter("chunk_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = chunkIds.ToArray()
        });
        cmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = callerPrincipals.ToArray()
        });

        var authorized = new HashSet<Guid>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            authorized.Add(reader.GetGuid(0));

        return authorized;
    }
}
