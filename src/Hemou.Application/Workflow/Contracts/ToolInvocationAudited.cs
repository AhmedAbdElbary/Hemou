using Mediator;

namespace Hemou.Application.Workflow.Contracts;

public sealed record ToolInvocationAudited(
    string ToolName,
    string UserSubject,
    string Status,
    long DurationMs,
    DateTimeOffset OccurredAtUtc) : INotification;
