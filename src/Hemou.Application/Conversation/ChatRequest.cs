namespace Hemou.Application.Conversation;

public sealed record ChatRequest(
    string ConversationId,
    string Message);
