namespace Hemou.Application.Conversation.Contracts;

public sealed record DsrMessageExportDto(
    Guid Id,
    string Role,
    string Content,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<DsrFeedbackExportDto> Feedback);
