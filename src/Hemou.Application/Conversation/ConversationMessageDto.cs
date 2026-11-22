namespace Hemou.Application.Conversation;

public sealed record ConversationMessageDto(
    Guid Id,
    string Role,
    string Content,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<CitationEventDto> Citations);
