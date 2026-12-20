using Hemou.Application.Common;

namespace Hemou.Application.Identity.Contracts;

public sealed record UserDataDeletionRequestedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    Guid RequestId,
    string SubjectId,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc,
    IReadOnlyList<string>? SubjectAliases = null) : IIntegrationEvent
{
    public const string EventTypeName = "UserDataDeletionRequested";

    public string EventType => EventTypeName;
    public int SchemaVersion => 1;
    public string ActorPrincipal => RequestedBy;
    public string ResourceId => $"dsr:{RequestId:D}";
}
