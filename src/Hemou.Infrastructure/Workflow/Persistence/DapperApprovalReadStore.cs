using Dapper;
using Hemou.Application.Workflow;
using Hemou.Application.Workflow.Contracts;
using Npgsql;

namespace Hemou.Infrastructure.Workflow.Persistence;

public sealed class DapperApprovalReadStore(
    NpgsqlDataSource dataSource,
    IToolRegistry toolRegistry,
    IDocumentAclChecker documentAclChecker,
    IWorkflowsSettingsProvider workflowsSettingsProvider) : IApprovalReadStore
{
    public async Task<IReadOnlyList<ApprovalSummaryDto>> ListApprovalsAsync(
        string callerSubject,
        bool isApprover,
        IReadOnlyCollection<string> callerScopes,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default)
    {
        var requesterPrincipal = $"user:{callerSubject}";
        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);

        var rows = (await conn.QueryAsync<ApprovalReadRow>(
            new CommandDefinition(
                """
                SELECT
                    id AS Id,
                    workflow_run_id AS WorkflowRunId,
                    tool_name AS ToolName,
                    target_resource AS TargetResource,
                    target_version_etag AS TargetVersionETag,
                    involved_document_ids AS InvolvedDocumentIds,
                    status AS Status,
                    requester_principal AS RequesterPrincipal,
                    approver_principal AS ApproverPrincipal,
                    executor_principal AS ExecutorPrincipal,
                    expires_at AS ExpiresAtUtc,
                    created_at AS CreatedAtUtc,
                    decided_at AS DecidedAtUtc,
                    executed_at AS ExecutedAtUtc,
                    row_version AS RowVersion
                FROM workflow.approval_requests
                WHERE requester_principal = @RequesterPrincipal OR @IsApprover = TRUE
                ORDER BY created_at DESC;
                """,
                new { RequesterPrincipal = requesterPrincipal, IsApprover = isApprover },
                cancellationToken: cancellationToken))).ToArray();

        var sodEnforced = workflowsSettingsProvider.GetSettings().EnforceSeparationOfDuties;
        var authorized = new List<ApprovalSummaryDto>(rows.Length);
        foreach (var row in rows)
        {
            if (!await IsAuthorizedAsync(row.RequesterPrincipal, row.ToolName, row.InvolvedDocumentIds, requesterPrincipal, isApprover, callerScopes, callerPrincipals, cancellationToken))
                continue;

            authorized.Add(new ApprovalSummaryDto(
                row.Id,
                row.WorkflowRunId,
                row.ToolName,
                row.TargetResource,
                row.TargetVersionETag,
                row.Status,
                row.RequesterPrincipal,
                row.ApproverPrincipal,
                row.ExecutorPrincipal,
                row.ExpiresAtUtc,
                row.CreatedAtUtc,
                row.DecidedAtUtc,
                row.ExecutedAtUtc,
                row.RowVersion,
                sodEnforced));
        }

        return authorized;
    }

    public async Task<ApprovalDetailDto?> GetApprovalDetailAsync(
        Guid approvalId,
        string callerSubject,
        bool isApprover,
        IReadOnlyCollection<string> callerScopes,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default)
    {
        var requesterPrincipal = $"user:{callerSubject}";
        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);

        var row = await conn.QueryFirstOrDefaultAsync<ApprovalReadRow>(
            new CommandDefinition(
                """
                SELECT
                    id AS Id,
                    workflow_run_id AS WorkflowRunId,
                    tool_name AS ToolName,
                    target_resource AS TargetResource,
                    target_version_etag AS TargetVersionETag,
                    before_state::text AS BeforeStateJson,
                    after_state::text AS AfterStateJson,
                    final_validated_args::text AS FinalValidatedArgsJson,
                    edited_args::text AS EditedArgsJson,
                    involved_document_ids AS InvolvedDocumentIds,
                    status AS Status,
                    requester_principal AS RequesterPrincipal,
                    approver_principal AS ApproverPrincipal,
                    executor_principal AS ExecutorPrincipal,
                    idempotency_key AS IdempotencyKey,
                    payload_hash AS PayloadHash,
                    execution_intent_recorded_at AS ExecutionIntentRecordedAtUtc,
                    expires_at AS ExpiresAtUtc,
                    created_at AS CreatedAtUtc,
                    decided_at AS DecidedAtUtc,
                    executed_at AS ExecutedAtUtc,
                    decision_note AS DecisionNote,
                    row_version AS RowVersion
                FROM workflow.approval_requests
                WHERE id = @Id
                  AND (requester_principal = @RequesterPrincipal OR @IsApprover = TRUE)
                LIMIT 1;
                """,
                new { Id = approvalId, RequesterPrincipal = requesterPrincipal, IsApprover = isApprover },
                cancellationToken: cancellationToken));

        if (row is null)
            return null;

        if (!await IsAuthorizedAsync(row.RequesterPrincipal, row.ToolName, row.InvolvedDocumentIds, requesterPrincipal, isApprover, callerScopes, callerPrincipals, cancellationToken))
            return null;

        return new ApprovalDetailDto(
            row.Id,
            row.WorkflowRunId,
            row.ToolName,
            row.TargetResource,
            row.TargetVersionETag,
            row.BeforeStateJson,
            row.AfterStateJson,
            row.FinalValidatedArgsJson,
            row.EditedArgsJson,
            row.InvolvedDocumentIds,
            row.Status,
            row.RequesterPrincipal,
            row.ApproverPrincipal,
            row.ExecutorPrincipal,
            row.IdempotencyKey,
            row.PayloadHash,
            row.ExecutionIntentRecordedAtUtc,
            row.ExpiresAtUtc,
            row.CreatedAtUtc,
            row.DecidedAtUtc,
            row.ExecutedAtUtc,
            row.DecisionNote,
            row.RowVersion,
            workflowsSettingsProvider.GetSettings().EnforceSeparationOfDuties);
    }

    public async Task<WorkflowRunDto?> GetWorkflowRunAsync(
        Guid workflowRunId,
        string callerSubject,
        bool isApprover,
        IReadOnlyCollection<string> callerScopes,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default)
    {
        var requesterPrincipal = $"user:{callerSubject}";
        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);

        var run = await conn.QueryFirstOrDefaultAsync<WorkflowRunReadRow>(
            new CommandDefinition(
                """
                SELECT
                    id AS Id,
                    conversation_id AS ConversationId,
                    requester_principal AS RequesterPrincipal,
                    involved_document_ids AS InvolvedDocumentIds,
                    status AS Status,
                    created_at AS CreatedAtUtc,
                    updated_at AS UpdatedAtUtc
                FROM workflow.workflow_runs
                WHERE id = @Id
                  AND (requester_principal = @RequesterPrincipal OR @IsApprover = TRUE)
                LIMIT 1;
                """,
                new { Id = workflowRunId, RequesterPrincipal = requesterPrincipal, IsApprover = isApprover },
                cancellationToken: cancellationToken));

        if (run is null)
            return null;

        if (!string.Equals(run.RequesterPrincipal, requesterPrincipal, StringComparison.Ordinal))
        {
            if (!isApprover)
                return null;

            var linkedTools = (await conn.QueryAsync<string>(
                new CommandDefinition(
                    "SELECT DISTINCT tool_name FROM workflow.approval_requests WHERE workflow_run_id = @RunId;",
                    new { RunId = workflowRunId },
                    cancellationToken: cancellationToken))).ToArray();

            foreach (var tool in linkedTools)
            {
                if (!HasRequiredScopes(tool, callerScopes))
                    return null;
            }

            if (!await documentAclChecker.HasAccessToAllAsync(run.InvolvedDocumentIds, callerPrincipals, cancellationToken))
                return null;
        }

        var steps = (await conn.QueryAsync<WorkflowStepReadRow>(
            new CommandDefinition(
                """
                SELECT
                    id AS Id,
                    ordinal AS Ordinal,
                    step_name AS StepName,
                    status AS Status,
                    summary_json::text AS SummaryJson,
                    created_at AS CreatedAtUtc
                FROM workflow.workflow_steps
                WHERE workflow_run_id = @RunId
                ORDER BY ordinal;
                """,
                new { RunId = workflowRunId },
                cancellationToken: cancellationToken)))
            .Select(s => new WorkflowStepDto(s.Id, s.Ordinal, s.StepName, s.Status, s.SummaryJson, s.CreatedAtUtc))
            .ToArray();

        return new WorkflowRunDto(
            run.Id,
            run.ConversationId,
            run.RequesterPrincipal,
            run.InvolvedDocumentIds,
            run.Status,
            steps,
            run.CreatedAtUtc,
            run.UpdatedAtUtc);
    }

    private async Task<bool> IsAuthorizedAsync(
        string rowRequesterPrincipal,
        string toolName,
        IReadOnlyCollection<Guid> involvedDocumentIds,
        string callerRequesterPrincipal,
        bool isApprover,
        IReadOnlyCollection<string> callerScopes,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken)
    {
        if (string.Equals(rowRequesterPrincipal, callerRequesterPrincipal, StringComparison.Ordinal))
            return true;

        if (!isApprover || !HasRequiredScopes(toolName, callerScopes))
            return false;

        return await documentAclChecker.HasAccessToAllAsync(involvedDocumentIds, callerPrincipals, cancellationToken);
    }

    private bool HasRequiredScopes(string toolName, IReadOnlyCollection<string> callerScopes)
    {
        var def = toolRegistry.Get(toolName);
        if (def is null)
            return false;

        return def.RequiredScopes.All(s => callerScopes.Contains(s, StringComparer.Ordinal));
    }
}
