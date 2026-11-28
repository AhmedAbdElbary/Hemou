using Dapper;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Audit;

public sealed class PostgresAuditEntryRepository(IDbConnectionFactory connectionFactory) : IAuditEntryRepository
{
    public async Task<AuditEntry> GetHeadAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        const string sql = """
            SELECT
                id AS Id,
                sequence_number AS SequenceNumber,
                occurred_at AS OccurredAtUtc,
                actor_principal AS ActorPrincipal,
                action_type AS ActionType,
                correlation_id AS CorrelationId,
                resource_id AS ResourceId,
                source_event_id AS SourceEventId,
                payload_digest AS PayloadDigest,
                prev_hash AS PrevHash,
                entry_hash AS EntryHash,
                chain_version AS ChainVersion
            FROM audit.audit_entries
            ORDER BY sequence_number DESC
            LIMIT 1;
            """;

        var row = await conn.QuerySingleOrDefaultAsync<AuditEntryRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return row is null
            ? AuditEntry.CreateGenesis()
            : AuditEntry.Rehydrate(
                new AuditEntryId(row.Id),
                row.SequenceNumber,
                row.OccurredAtUtc,
                row.ActorPrincipal,
                row.ActionType,
                row.CorrelationId,
                row.ResourceId,
                row.SourceEventId,
                new ChainHash(row.PayloadDigest),
                new ChainHash(row.PrevHash),
                new ChainHash(row.EntryHash),
                row.ChainVersion);
    }

    public async Task AppendAsync(
        AuditEntry entry,
        string redactedPayloadJson,
        DateTimeOffset payloadExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(redactedPayloadJson);

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        const string insertEntrySql = """
            INSERT INTO audit.audit_entries (
                sequence_number,
                id,
                occurred_at,
                actor_principal,
                action_type,
                correlation_id,
                resource_id,
                source_event_id,
                payload_digest,
                prev_hash,
                entry_hash,
                chain_version
            ) VALUES (
                @SequenceNumber,
                @Id,
                @OccurredAtUtc,
                @ActorPrincipal,
                @ActionType,
                @CorrelationId,
                @ResourceId,
                @SourceEventId,
                @PayloadDigest,
                @PrevHash,
                @EntryHash,
                @ChainVersion
            );
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            insertEntrySql,
            new
            {
                entry.SequenceNumber,
                Id = entry.Id.Value,
                entry.OccurredAtUtc,
                entry.ActorPrincipal,
                entry.ActionType,
                entry.CorrelationId,
                entry.ResourceId,
                entry.SourceEventId,
                PayloadDigest = entry.PayloadDigest.Value,
                PrevHash = entry.PrevHash.Value,
                EntryHash = entry.EntryHash.Value,
                entry.ChainVersion
            },
            transaction: tx,
            cancellationToken: cancellationToken));

        const string insertPayloadSql = """
            INSERT INTO audit.audit_payloads (
                audit_entry_id,
                redacted_payload_json,
                expires_at
            ) VALUES (
                @AuditEntryId,
                CAST(@RedactedPayloadJson AS jsonb),
                @ExpiresAtUtc
            );
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            insertPayloadSql,
            new
            {
                AuditEntryId = entry.Id.Value,
                RedactedPayloadJson = redactedPayloadJson,
                ExpiresAtUtc = payloadExpiresAtUtc
            },
            transaction: tx,
            cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);
    }
}
