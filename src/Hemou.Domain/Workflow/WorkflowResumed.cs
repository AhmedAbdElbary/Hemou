using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record WorkflowResumed(
    WorkflowRunId WorkflowRunId,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
