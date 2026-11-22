using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record WorkflowPausedForApproval(
    WorkflowRunId WorkflowRunId,
    ApprovalId ApprovalId,
    string ToolName,
    string TargetResource,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
