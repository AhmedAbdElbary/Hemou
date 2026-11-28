using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record ApprovalDecisionAuditedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    Guid ApprovalRequestId,
    Guid WorkflowRunId,
    string ToolName,
    string TargetResource,
    string Outcome,
    string RequesterPrincipal,
    string? ApproverPrincipal,
    string? ExecutorPrincipal,
    string PayloadHash) : IIntegrationEvent
{
    public string EventType => "ApprovalDecisionAudited";
    public int SchemaVersion => 1;
    public string ResourceId => $"approval:{ApprovalRequestId:D}";
}
