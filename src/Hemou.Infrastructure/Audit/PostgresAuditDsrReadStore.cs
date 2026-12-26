using Dapper;
using Hemou.Application.Audit.Contracts;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Audit;

public sealed class PostgresAuditDsrReadStore(IDbConnectionFactory connectionFactory)
    : IAuditDsrReadStore
{
    public async Task<IReadOnlyList<DsrAuditEntryExportDto>> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        const string sql = """
            SELECT
                sequence_number AS SequenceNumber,
                id AS Id,
                occurred_at AS OccurredAtUtc,
                actor_principal AS ActorPrincipal,
                action_type AS ActionType,
                correlation_id AS CorrelationId,
                resource_id AS ResourceId
            FROM audit.audit_entries
            WHERE actor_principal = ANY(@SubjectPrincipals)
            ORDER BY sequence_number ASC;
            """;

        var rows = await conn.QueryAsync<(long SequenceNumber, Guid Id, DateTimeOffset OccurredAtUtc, string ActorPrincipal, string ActionType, string CorrelationId, string ResourceId)>(
            new CommandDefinition(sql, new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId) }, cancellationToken: cancellationToken));

        return rows
            .Select(r => new DsrAuditEntryExportDto(
                r.SequenceNumber,
                r.Id,
                r.OccurredAtUtc,
                r.ActorPrincipal,
                r.ActionType,
                r.CorrelationId,
                r.ResourceId))
            .ToArray();
    }
}
