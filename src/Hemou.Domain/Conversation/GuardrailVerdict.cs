namespace Hemou.Domain.Conversation;

public sealed record GuardrailVerdict(
    GuardrailStatus Status,
    string Text,
    double RiskScore,
    string? Reason = null)
{
    public static GuardrailVerdict Allow(string text) =>
        new(GuardrailStatus.Allowed, text, 0.0);

    public static GuardrailVerdict Sanitize(string sanitizedText, double riskScore, string reason) =>
        new(GuardrailStatus.Sanitized, sanitizedText, riskScore, reason);

    public static GuardrailVerdict Block(double riskScore, string reason) =>
        new(GuardrailStatus.Blocked, string.Empty, riskScore, reason);
}
