using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record ApprovalRejected(
    ApprovalId ApprovalId,
    WorkflowRunId WorkflowRunId,
    Principal ApproverPrincipal,
    string? DecisionNote,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
