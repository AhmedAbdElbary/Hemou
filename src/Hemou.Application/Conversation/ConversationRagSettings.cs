namespace Hemou.Application.Conversation;

public sealed record ConversationRagSettings(
    int ContextWindowTokens = 4096,
    int OutputReserveTokens = 512,
    int MaxHistoryTokens = 1024,
    double AbstentionRerankerThreshold = 0.0,
    double AbstentionFallbackMinVectorScore = 0.35,
    bool AbstentionFallbackRequireKeywordHit = true,
    int MaxToolCallsPerTurn = 3,
    int MaxToolResultTokens = 1024);
