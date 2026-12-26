namespace Hemou.Application.Workflow.Contracts;

public sealed record DsrApprovalRequestExportDto(
    Guid Id,
    Guid WorkflowRunId,
    string ToolName,
    string TargetResource,
    string Status,
    string RequesterPrincipal,
    string? ApproverPrincipal,
    string? ExecutorPrincipal,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    DateTimeOffset? ExecutedAtUtc);
