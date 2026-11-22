namespace Hemou.Application.Workflow.Contracts;

public sealed record ApprovalSummaryDto(
    Guid Id,
    Guid WorkflowRunId,
    string ToolName,
    string TargetResource,
    string? TargetVersionETag,
    string Status,
    string RequesterPrincipal,
    string? ApproverPrincipal,
    string? ExecutorPrincipal,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    DateTimeOffset? ExecutedAtUtc,
    int RowVersion = 1,
    bool SeparationOfDutiesEnforced = true);
