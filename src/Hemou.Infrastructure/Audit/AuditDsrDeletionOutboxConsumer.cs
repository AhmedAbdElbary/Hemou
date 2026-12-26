using System.Text.Json;
using Dapper;
using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using Npgsql;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Audit;

public sealed class AuditDsrDeletionOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IDbSession dbSession,
    IOptions<AuditOptions> auditOptions,
    IPrivacySettingsProvider? privacySettingsProvider = null,
    IDataSubjectDeletionStepTracker? stepTracker = null,
    TimeProvider? timeProvider = null) : IOutboxConsumer
{
    private const string StepName = "audit";
    private const string TombstoneActionType = "AuditPayloadTombstoned";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ConsumerName => "audit-dsr-deletion";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!string.Equals(message.EventType, UserDataDeletionRequestedV1.EventTypeName, StringComparison.Ordinal))
            return;

        var evt = JsonSerializer.Deserialize<UserDataDeletionRequestedV1>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize UserDataDeletionRequestedV1 payload.");

        var nowUtc = (timeProvider ?? TimeProvider.System).GetUtcNow().ToUniversalTime();
        var reasonCode = privacySettingsProvider?.GetSettings().AuditTombstoneReasonCode ?? "gdpr-erasure";

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        dbSession.Attach((NpgsqlConnection)conn, (NpgsqlTransaction)tx);
        try
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_xact_lock(@LockKey);",
                new { LockKey = AuditOutboxConsumer.ChainAdvisoryLockKey },
                transaction: tx,
                cancellationToken: cancellationToken));

            const string dedupeSql = """
                INSERT INTO hemou_meta.outbox_consumer_dedupe (consumer_name, event_id)
                VALUES (@ConsumerName, @EventId)
                ON CONFLICT (consumer_name, event_id) DO NOTHING;
                """;

            var inserted = await conn.ExecuteAsync(new CommandDefinition(
                dedupeSql,
                new { ConsumerName, message.EventId },
                transaction: tx,
                cancellationToken: cancellationToken));

            if (inserted == 0)
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

            const string deletePayloadsSql = """
                DELETE FROM audit.audit_payloads p
                USING audit.audit_entries e
                WHERE p.audit_entry_id = e.id
                  AND (
                      e.actor_principal = ANY(@SubjectPrincipals)
                      OR e.resource_id = @UserResourceId
                      OR p.redacted_payload_json ->> 'SubjectId' = ANY(@SubjectPrincipals)
                      OR p.redacted_payload_json ->> 'subjectId' = ANY(@SubjectPrincipals)
                  );
                """;

            var removedCount = await conn.ExecuteAsync(new CommandDefinition(
                deletePayloadsSql,
                new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(evt.SubjectId), UserResourceId = $"user:{evt.SubjectId}" },
                transaction: tx,
                cancellationToken: cancellationToken));

            const string headSql = """
                SELECT
                    sequence_number AS SequenceNumber,
                    entry_hash AS EntryHash
                FROM audit.audit_entries
                ORDER BY sequence_number DESC
                LIMIT 1;
                """;

            var head = await conn.QuerySingleAsync<(long SequenceNumber, string EntryHash)>(new CommandDefinition(
                headSql,
                transaction: tx,
                cancellationToken: cancellationToken));

            var payloadJson = JsonSerializer.Serialize(new
            {
                RequestId = evt.RequestId,
                ReasonCode = reasonCode,
                PayloadsRemoved = removedCount
            });
            var payloadDigest = AuditCanonicalSerializer.ComputePayloadDigest(payloadJson);

            var correlationId = string.IsNullOrWhiteSpace(message.CorrelationId)
                ? evt.RequestId.ToString("D")
                : message.CorrelationId;

            var entry = AuditEntry.AppendNext(
                head.SequenceNumber + 1,
                AuditEntryId.New(),
                nowUtc,
                "system:dsr-tombstone",
                TombstoneActionType,
                correlationId,
                $"dsr:{evt.RequestId:D}",
                null,
                payloadDigest,
                new ChainHash(head.EntryHash),
                removedCount);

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

            var expiresAt = entry.OccurredAtUtc.AddDays(auditOptions.Value.PayloadRetentionDays);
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
                    RedactedPayloadJson = payloadJson,
                    ExpiresAtUtc = expiresAt
                },
                transaction: tx,
                cancellationToken: cancellationToken));

            if (stepTracker is not null)
                await stepTracker.MarkStepCompletedAsync(evt.RequestId, StepName, cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        finally
        {
            dbSession.Clear();
        }
    }
}
