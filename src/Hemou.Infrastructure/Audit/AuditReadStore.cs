using System.Text;
using Dapper;
using Hemou.Application.Audit;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Audit;

public sealed class AuditReadStore(IDbConnectionFactory connectionFactory) : IAuditReadStore
{
    public async Task<IReadOnlyList<AuditEntryDto>> ListAsync(
        AuditFilter filter,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var sql = new StringBuilder("""
            SELECT
                e.sequence_number AS SequenceNumber,
                e.id AS Id,
                e.occurred_at AS OccurredAtUtc,
                e.actor_principal AS ActorPrincipal,
                e.action_type AS ActionType,
                e.correlation_id AS CorrelationId,
                e.resource_id AS ResourceId,
                e.payload_digest AS PayloadDigest,
                e.prev_hash AS PrevHash,
                e.entry_hash AS EntryHash,
                e.chain_version AS ChainVersion,
                p.redacted_payload_json::text AS SurvivingPayloadJson
            FROM audit.audit_entries e
            LEFT JOIN audit.audit_payloads p ON p.audit_entry_id = e.id
            WHERE 1 = 1
            """);

        var parameters = new DynamicParameters();
        if (!string.IsNullOrWhiteSpace(filter.ActorPrincipal))
        {
            sql.Append(" AND e.actor_principal = @ActorPrincipal");
            parameters.Add("ActorPrincipal", filter.ActorPrincipal.Trim());
        }

        if (filter.FromUtc.HasValue)
        {
            sql.Append(" AND e.occurred_at >= @FromUtc");
            parameters.Add("FromUtc", filter.FromUtc.Value.ToUniversalTime());
        }

        if (filter.ToUtc.HasValue)
        {
            sql.Append(" AND e.occurred_at <= @ToUtc");
            parameters.Add("ToUtc", filter.ToUtc.Value.ToUniversalTime());
        }

        if (!string.IsNullOrWhiteSpace(filter.ActionType))
        {
            sql.Append(" AND e.action_type = @ActionType");
            parameters.Add("ActionType", filter.ActionType.Trim());
        }

        if (!string.IsNullOrWhiteSpace(filter.ToolName))
        {
            sql.Append(" AND (p.redacted_payload_json->>'ToolName' = @ToolName OR e.resource_id = @ToolResource)");
            parameters.Add("ToolName", filter.ToolName.Trim());
            parameters.Add("ToolResource", $"tool:{filter.ToolName.Trim()}");
        }

        var limit = Math.Clamp(filter.Limit, 1, 1000);
        var offset = Math.Max(0, filter.Offset);
        sql.Append(" ORDER BY e.sequence_number DESC LIMIT @Limit OFFSET @Offset;");
        parameters.Add("Limit", limit);
        parameters.Add("Offset", offset);

        var rows = await conn.QueryAsync<AuditEntryRow>(
            new CommandDefinition(sql.ToString(), parameters, cancellationToken: cancellationToken));

        return rows.Select(r => new AuditEntryDto(
            r.SequenceNumber,
            r.Id,
            r.OccurredAtUtc,
            r.ActorPrincipal,
            r.ActionType,
            r.CorrelationId,
            r.ResourceId,
            r.PayloadDigest,
            r.PrevHash,
            r.EntryHash,
            r.ChainVersion,
            r.SurvivingPayloadJson)).ToArray();
    }

    public async Task<IReadOnlyList<AuditVerificationEntry>> GetAllForVerificationAsync(
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        const string sql = """
            SELECT
                e.id AS Id,
                e.sequence_number AS SequenceNumber,
                e.occurred_at AS OccurredAtUtc,
                e.actor_principal AS ActorPrincipal,
                e.action_type AS ActionType,
                e.correlation_id AS CorrelationId,
                e.resource_id AS ResourceId,
                e.source_event_id AS SourceEventId,
                e.payload_digest AS PayloadDigest,
                e.prev_hash AS PrevHash,
                e.entry_hash AS EntryHash,
                e.chain_version AS ChainVersion,
                p.redacted_payload_json::text AS SurvivingPayloadJson
            FROM audit.audit_entries e
            LEFT JOIN audit.audit_payloads p ON p.audit_entry_id = e.id
            ORDER BY e.sequence_number ASC;
            """;

        var rows = await conn.QueryAsync<AuditEntryRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return rows
            .Select(r => new AuditVerificationEntry(
                AuditEntry.Rehydrate(
                    new AuditEntryId(r.Id),
                    r.SequenceNumber,
                    r.OccurredAtUtc,
                    r.ActorPrincipal,
                    r.ActionType,
                    r.CorrelationId,
                    r.ResourceId,
                    r.SourceEventId,
                    new ChainHash(r.PayloadDigest),
                    new ChainHash(r.PrevHash),
                    new ChainHash(r.EntryHash),
                    r.ChainVersion),
                r.SurvivingPayloadJson))
            .ToArray();
    }
}
