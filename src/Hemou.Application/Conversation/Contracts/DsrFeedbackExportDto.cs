namespace Hemou.Application.Conversation.Contracts;

public sealed record DsrFeedbackExportDto(
    Guid Id,
    string Rating,
    string? ReasonTag,
    string? Comment,
    DateTimeOffset CreatedAtUtc);
