using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record ApprovalGranted(
    ApprovalId ApprovalId,
    WorkflowRunId WorkflowRunId,
    Principal ApproverPrincipal,
    IdempotencyKey IdempotencyKey,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
