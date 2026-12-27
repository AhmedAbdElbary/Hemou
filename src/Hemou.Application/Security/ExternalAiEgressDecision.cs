namespace Hemou.Application.Security;

public sealed record ExternalAiEgressDecision(
    ExternalAiEgressDecisionKind Kind,
    string? Reason = null);
