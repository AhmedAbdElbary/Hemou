namespace Hemou.Application.Conversation;

public sealed record BuiltRagPrompt(
    string SystemPrompt,
    IReadOnlyList<ConversationTurnInput> History,
    string UserMessage,
    string Nonce);
