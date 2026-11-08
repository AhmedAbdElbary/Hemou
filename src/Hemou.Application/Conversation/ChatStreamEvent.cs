namespace Hemou.Application.Conversation;

public sealed record ChatStreamEvent(
    string Type,
    string? Content = null,
    string? ModelId = null);
