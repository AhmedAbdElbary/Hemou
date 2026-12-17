using Hemou.SharedKernel;

namespace Hemou.Domain.Conversation;

public sealed record AnswerFeedbackRecorded(
    Guid ConversationId,
    Guid MessageId,
    string UserPrincipal,
    FeedbackRating Rating,
    string? ReasonTag,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
