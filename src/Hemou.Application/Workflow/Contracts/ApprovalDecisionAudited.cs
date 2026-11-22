using Mediator;

namespace Hemou.Application.Workflow.Contracts;

public sealed record ApprovalDecisionAudited(
    Guid ApprovalId,
    Guid WorkflowRunId,
    string ToolName,
    string TargetResource,
    string Outcome,
    string RequesterPrincipal,
    string? ApproverPrincipal,
    string? ExecutorPrincipal,
    string PayloadHash,
    DateTimeOffset OccurredAtUtc) : INotification;
