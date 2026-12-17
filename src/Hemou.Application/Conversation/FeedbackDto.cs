namespace Hemou.Application.Conversation;

public sealed record FeedbackDto(
    Guid MessageId,
    string Rating,
    string? ReasonTag,
    string? Comment,
    DateTimeOffset CreatedAtUtc);
