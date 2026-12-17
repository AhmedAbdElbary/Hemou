namespace Hemou.Application.Conversation;

public sealed record ConversationTurnInput(
    string Role,
    string Content);
