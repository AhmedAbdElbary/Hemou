namespace Hemou.Application.Conversation;

public sealed record ConversationDetailDto(
    Guid Id,
    string Title,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<ConversationMessageDto> Messages);
