namespace Hemou.Application.Conversation;

public sealed record ChatRequest(
    string ConversationId,
    string Message,
    string? DocumentType = null,
    string? Source = null,
    bool IncludeSuperseded = false,
    string? Mode = null,
    IReadOnlyList<string>? Scopes = null);
