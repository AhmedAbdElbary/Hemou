using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record ApprovalReconfirmationRequired(
    ApprovalId ApprovalId,
    WorkflowRunId WorkflowRunId,
    string Reason,
    string? NewTargetVersionETag,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
