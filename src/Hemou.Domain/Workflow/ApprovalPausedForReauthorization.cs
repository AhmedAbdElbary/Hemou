using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record ApprovalPausedForReauthorization(
    ApprovalId ApprovalId,
    WorkflowRunId WorkflowRunId,
    string Reason,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
