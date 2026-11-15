namespace Hemou.Application.Conversation;

public sealed record AllocatedPromptBudget(
    IReadOnlyList<ConversationTurnInput> IncludedHistory,
    IReadOnlyList<PackedEvidenceChunk> IncludedChunks,
    string? TruncatedStructuredRowsText,
    int TotalEstimatedTokens);
