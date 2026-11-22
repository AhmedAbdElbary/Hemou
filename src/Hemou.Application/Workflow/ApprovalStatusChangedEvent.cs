namespace Hemou.Application.Workflow;

public sealed record ApprovalStatusChangedEvent(
    string EventId,
    Guid ApprovalId,
    Guid WorkflowRunId,
    string ToolName,
    string TargetResource,
    string Status,
    string RequesterPrincipal,
    IReadOnlyList<Guid> InvolvedDocumentIds,
    DateTimeOffset OccurredAtUtc);
