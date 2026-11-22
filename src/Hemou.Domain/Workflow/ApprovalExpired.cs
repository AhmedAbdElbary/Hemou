using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record ApprovalExpired(
    ApprovalId ApprovalId,
    WorkflowRunId WorkflowRunId,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
