using System.Text.Json;
using Dapper;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Audit;

public sealed class AuditRetentionWorker(
    IDbConnectionFactory connectionFactory,
    IOptions<AuditOptions> options,
    ILogger<AuditRetentionWorker> logger,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<int> PurgeExpiredPayloadsAsync(
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = Clock.GetUtcNow().ToUniversalTime();
        var cutoff = (asOfUtc ?? nowUtc).ToUniversalTime();

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        await conn.ExecuteAsync(new CommandDefinition(
            "SELECT pg_advisory_xact_lock(@LockKey);",
            new { LockKey = AuditOutboxConsumer.ChainAdvisoryLockKey },
            transaction: tx,
            cancellationToken: cancellationToken));

        const string deleteSql = """
            DELETE FROM audit.audit_payloads
            WHERE expires_at <= @CutoffUtc;
            """;

        var purgedCount = await conn.ExecuteAsync(new CommandDefinition(
            deleteSql,
            new { CutoffUtc = cutoff },
            transaction: tx,
            cancellationToken: cancellationToken));

        if (purgedCount == 0)
        {
            await tx.CommitAsync(cancellationToken);
            return 0;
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

        var payloadJson = JsonSerializer.Serialize(new
        {
            PurgedCount = purgedCount,
            CutoffUtc = cutoff
        });
        var payloadDigest = AuditCanonicalSerializer.ComputePayloadDigest(payloadJson);

        var entry = AuditEntry.AppendNext(
            head.SequenceNumber + 1,
            AuditEntryId.New(),
            nowUtc,
            "system:retention-worker",
            "RetentionPayloadPurged",
            Guid.NewGuid().ToString("D"),
            "audit:retention",
            null,
            payloadDigest,
            new ChainHash(head.EntryHash),
            purgedCount);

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
                RedactedPayloadJson = payloadJson,
                ExpiresAtUtc = expiresAt
            },
            transaction: tx,
            cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);
        return purgedCount;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(options.Value.RetentionPollIntervalSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PurgeExpiredPayloadsAsync(cancellationToken: stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error in AuditRetentionWorker loop.");
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
