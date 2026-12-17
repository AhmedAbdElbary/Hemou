namespace Hemou.Application.Audit;

public sealed record AuditFilter(
    string? ActorPrincipal = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    string? ToolName = null,
    string? ActionType = null,
    int Limit = 100,
    int Offset = 0);
