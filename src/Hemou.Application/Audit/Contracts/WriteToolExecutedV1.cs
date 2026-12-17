using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record WriteToolExecutedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    Guid WorkflowRunId,
    Guid ApprovalRequestId,
    string ToolName,
    string TargetResource,
    string Status,
    string PayloadHash) : IIntegrationEvent
{
    public string EventType => "WriteToolExecuted";
    public int SchemaVersion => 1;
    public string ResourceId => TargetResource;
}
