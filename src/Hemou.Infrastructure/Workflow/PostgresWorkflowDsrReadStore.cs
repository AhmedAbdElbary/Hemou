using Dapper;
using Hemou.Application.Workflow.Contracts;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class PostgresWorkflowDsrReadStore(IDbConnectionFactory connectionFactory)
    : IWorkflowDsrReadStore
{
    public async Task<DsrWorkflowExportDto> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        const string runsSql = """
            SELECT
                id AS Id,
                conversation_id AS ConversationId,
                requester_principal AS RequesterPrincipal,
                status AS Status,
                created_at AS CreatedAtUtc,
                updated_at AS UpdatedAtUtc
            FROM workflow.workflow_runs
            WHERE requester_principal = ANY(@SubjectPrincipals)
            ORDER BY created_at ASC;
            """;

        var runRows = await conn.QueryAsync<(Guid Id, Guid ConversationId, string RequesterPrincipal, string Status, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc)>(
            new CommandDefinition(runsSql, new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId) }, cancellationToken: cancellationToken));

        var runs = runRows
            .Select(r => new DsrWorkflowRunExportDto(
                r.Id,
                r.ConversationId,
                r.RequesterPrincipal,
                r.Status,
                r.CreatedAtUtc,
                r.UpdatedAtUtc))
            .ToArray();

        const string approvalsSql = """
            SELECT
                id AS Id,
                workflow_run_id AS WorkflowRunId,
                tool_name AS ToolName,
                target_resource AS TargetResource,
                status AS Status,
                requester_principal AS RequesterPrincipal,
                approver_principal AS ApproverPrincipal,
                executor_principal AS ExecutorPrincipal,
                created_at AS CreatedAtUtc,
                decided_at AS DecidedAtUtc,
                executed_at AS ExecutedAtUtc
            FROM workflow.approval_requests
            WHERE requester_principal = ANY(@SubjectPrincipals)
               OR approver_principal = ANY(@SubjectPrincipals)
               OR executor_principal = ANY(@SubjectPrincipals)
            ORDER BY created_at ASC;
            """;

        var approvalRows = await conn.QueryAsync<(Guid Id, Guid WorkflowRunId, string ToolName, string TargetResource, string Status, string RequesterPrincipal, string? ApproverPrincipal, string? ExecutorPrincipal, DateTimeOffset CreatedAtUtc, DateTimeOffset? DecidedAtUtc, DateTimeOffset? ExecutedAtUtc)>(
            new CommandDefinition(approvalsSql, new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId) }, cancellationToken: cancellationToken));

        var approvals = approvalRows
            .Select(a => new DsrApprovalRequestExportDto(
                a.Id,
                a.WorkflowRunId,
                a.ToolName,
                a.TargetResource,
                a.Status,
                a.RequesterPrincipal,
                a.ApproverPrincipal,
                a.ExecutorPrincipal,
                a.CreatedAtUtc,
                a.DecidedAtUtc,
                a.ExecutedAtUtc))
            .ToArray();

        return new DsrWorkflowExportDto(runs, approvals);
    }
}
