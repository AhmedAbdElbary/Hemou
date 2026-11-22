using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record WriteToolExecuted(
    ApprovalId ApprovalId,
    WorkflowRunId WorkflowRunId,
    string ToolName,
    string TargetResource,
    Principal ExecutorPrincipal,
    IdempotencyKey IdempotencyKey,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
