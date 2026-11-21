using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed record ReadToolExecuted(
    string ToolName,
    string UserSubject,
    string Status,
    long DurationMs,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
