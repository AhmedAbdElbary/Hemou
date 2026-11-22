using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record ApprovalExecutionFailed(
    ApprovalId ApprovalId,
    WorkflowRunId WorkflowRunId,
    string Reason,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
