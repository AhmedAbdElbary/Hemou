namespace Hemou.Application.Conversation;

public sealed record AbstentionDecision(
    bool ShouldAbstain,
    string? Message);
