using System.Data.Common;
using Dapper;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Retrieval;

public sealed class PostgresCodeProjectionWriter(
    IDbSession dbSession,
    IDbConnectionFactory connectionFactory) : ICodeProjectionWriter
{
    public async Task UpdateSourceAclAsync(
        string sourceContext,
        IReadOnlyCollection<Guid> sourceEntityIds,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceContext))
            throw new ArgumentException("SourceContext cannot be empty.", nameof(sourceContext));

        ArgumentNullException.ThrowIfNull(sourceEntityIds);
        ArgumentNullException.ThrowIfNull(allowedPrincipals);

        if (allowedPrincipals.Count == 0)
            throw new ArgumentException("AllowedPrincipals cannot be empty (deny-by-default).", nameof(allowedPrincipals));

        if (sourceEntityIds.Count == 0)
            return;

        if (dbSession.Connection is not null && dbSession.Transaction is not null)
        {
            await UpdateSourceAclInternalAsync(
                dbSession.Connection,
                dbSession.Transaction,
                sourceContext,
                sourceEntityIds,
                allowedPrincipals,
                cancellationToken);
            return;
        }

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await UpdateSourceAclInternalAsync(
            conn,
            tx,
            sourceContext,
            sourceEntityIds,
            allowedPrincipals,
            cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    public async Task DeleteSourceChunksAsync(
        string sourceContext,
        Guid sourceEntityId,
        CancellationToken cancellationToken = default)
    {
        await DeleteSourceChunksBatchAsync(sourceContext, [sourceEntityId], cancellationToken);
    }

    public async Task DeleteSourceChunksBatchAsync(
        string sourceContext,
        IReadOnlyCollection<Guid> sourceEntityIds,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceContext))
            throw new ArgumentException("SourceContext cannot be empty.", nameof(sourceContext));

        ArgumentNullException.ThrowIfNull(sourceEntityIds);
        if (sourceEntityIds.Count == 0)
            return;

        if (dbSession.Connection is not null && dbSession.Transaction is not null)
        {
            await DeleteSourceChunksInternalAsync(
                dbSession.Connection,
                dbSession.Transaction,
                sourceContext,
                sourceEntityIds,
                cancellationToken);
            return;
        }

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await DeleteSourceChunksInternalAsync(
            conn,
            tx,
            sourceContext,
            sourceEntityIds,
            cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private static async Task UpdateSourceAclInternalAsync(
        DbConnection connection,
        DbTransaction transaction,
        string sourceContext,
        IReadOnlyCollection<Guid> sourceEntityIds,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE retrieval.chunks
            SET allowed_principals = @AllowedPrincipals
            WHERE source_context = @SourceContext
              AND source_entity_id = ANY(@SourceEntityIds);
            """;

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                SourceContext = sourceContext.Trim(),
                SourceEntityIds = sourceEntityIds.ToArray(),
                AllowedPrincipals = allowedPrincipals.ToArray()
            },
            transaction: transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task DeleteSourceChunksInternalAsync(
        DbConnection connection,
        DbTransaction transaction,
        string sourceContext,
        IReadOnlyCollection<Guid> sourceEntityIds,
        CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM retrieval.chunks
            WHERE source_context = @SourceContext
              AND source_entity_id = ANY(@SourceEntityIds);
            """;

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                SourceContext = sourceContext.Trim(),
                SourceEntityIds = sourceEntityIds.ToArray()
            },
            transaction: transaction,
            cancellationToken: cancellationToken));
    }
}
