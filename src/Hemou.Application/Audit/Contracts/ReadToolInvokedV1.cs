using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record ReadToolInvokedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    string ToolName,
    string Status,
    long DurationMs) : IIntegrationEvent
{
    public string EventType => "ReadToolInvoked";
    public int SchemaVersion => 1;
    public string ResourceId => $"tool:{ToolName}";
}
