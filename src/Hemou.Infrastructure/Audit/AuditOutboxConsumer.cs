using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Hemou.Application.Audit.Contracts;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Audit;

public sealed class AuditOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IPiiRedactor piiRedactor,
    IOptions<AuditOptions> options) : IOutboxConsumer
{
    public const long ChainAdvisoryLockKey = 600001001L;

    public string ConsumerName => "audit-log";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        await conn.ExecuteAsync(new CommandDefinition(
            "SELECT pg_advisory_xact_lock(@LockKey);",
            new { LockKey = ChainAdvisoryLockKey },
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

        var (actorPrincipal, correlationId, resourceId) = ExtractEnvelopeFields(message);
        actorPrincipal = piiRedactor.RedactText(actorPrincipal);

        var payloadToRedact = StripDsrAliasesIfPresent(message.EventType, message.PayloadJson);
        var redactedPayloadJson = piiRedactor.RedactJson(payloadToRedact);
        var payloadDigest = AuditCanonicalSerializer.ComputePayloadDigest(redactedPayloadJson);

        var entry = AuditEntry.AppendNext(
            head.SequenceNumber + 1,
            AuditEntryId.New(),
            message.OccurredAtUtc,
            actorPrincipal,
            message.EventType,
            correlationId,
            resourceId,
            message.EventId,
            payloadDigest,
            new ChainHash(head.EntryHash));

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

        var expiresAt = entry.OccurredAtUtc.AddDays(options.Value.PayloadRetentionDays);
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
                ExpiresAtUtc = expiresAt
            },
            transaction: tx,
            cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);
    }

    private static (string ActorPrincipal, string CorrelationId, string ResourceId) ExtractEnvelopeFields(OutboxMessageRecord message)
    {
        var actor = "system";
        var correlation = string.IsNullOrWhiteSpace(message.CorrelationId)
            ? message.EventId.ToString("D")
            : message.CorrelationId;
        var resource = $"event:{message.EventId:D}";

        try
        {
            using var doc = JsonDocument.Parse(message.PayloadJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("ActorPrincipal", out var actorEl) && actorEl.ValueKind == JsonValueKind.String)
                actor = actorEl.GetString() ?? actor;
            if (root.TryGetProperty("CorrelationId", out var corrEl) && corrEl.ValueKind == JsonValueKind.String)
                correlation = corrEl.GetString() ?? correlation;
            if (root.TryGetProperty("ResourceId", out var resEl) && resEl.ValueKind == JsonValueKind.String)
                resource = resEl.GetString() ?? resource;
        }
        catch (JsonException)
        {
        }

        return (actor, correlation, resource);
    }

    private static string StripDsrAliasesIfPresent(string eventType, string payloadJson)
    {
        if (!string.Equals(eventType, "UserDataDeletionRequested", StringComparison.Ordinal))
            return payloadJson;

        try
        {
            if (JsonNode.Parse(payloadJson) is JsonObject obj)
            {
                obj.Remove("SubjectAliases");
                obj.Remove("subjectAliases");
                return obj.ToJsonString();
            }
        }
        catch (JsonException)
        {
        }

        return payloadJson;
    }
}
