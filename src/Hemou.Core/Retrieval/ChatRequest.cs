namespace Hemou.Core.Retrieval;

public sealed record ChatRequest(
    string ConversationId,
    string Message);