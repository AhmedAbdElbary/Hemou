using System.Text;
using Dapper;
using Hemou.Application.Identity.Privacy;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Identity;

public sealed class PostgresDataSubjectRequestReadStore(IDbConnectionFactory connectionFactory)
    : IDataSubjectRequestReadStore
{
    public async Task<DataSubjectRequestDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        const string sql = """
            SELECT
                id AS Id,
                request_type AS RequestType,
                subject_id AS SubjectId,
                status AS Status,
                requested_by AS RequestedBy,
                requested_at_utc AS RequestedAtUtc,
                completed_at_utc AS CompletedAtUtc,
                failure_reason AS FailureReason,
                completed_steps AS CompletedSteps
            FROM identity.data_subject_requests
            WHERE id = @Id;
            """;

        var row = await conn.QuerySingleOrDefaultAsync<DataSubjectRequestRow>(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));

        return row is null ? null : Map(row);
    }

    public async Task<IReadOnlyList<DataSubjectRequestDto>> ListAsync(
        string? subjectId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var sql = new StringBuilder("""
            SELECT
                id AS Id,
                request_type AS RequestType,
                subject_id AS SubjectId,
                status AS Status,
                requested_by AS RequestedBy,
                requested_at_utc AS RequestedAtUtc,
                completed_at_utc AS CompletedAtUtc,
                failure_reason AS FailureReason,
                completed_steps AS CompletedSteps
            FROM identity.data_subject_requests
            """);

        var parameters = new DynamicParameters();
        if (!string.IsNullOrWhiteSpace(subjectId))
        {
            sql.Append(" WHERE subject_id = @SubjectId");
            parameters.Add("SubjectId", subjectId.Trim());
        }

        sql.Append(" ORDER BY requested_at_utc DESC;");

        var rows = await conn.QueryAsync<DataSubjectRequestRow>(
            new CommandDefinition(sql.ToString(), parameters, cancellationToken: cancellationToken));

        return rows.Select(Map).ToArray();
    }

    private static DataSubjectRequestDto Map(DataSubjectRequestRow row) =>
        new(
            row.Id,
            row.RequestType,
            row.SubjectId,
            row.Status,
            row.RequestedBy,
            row.RequestedAtUtc,
            row.CompletedAtUtc,
            row.FailureReason,
            row.CompletedSteps ?? []);
}
