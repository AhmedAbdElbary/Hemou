namespace Hemou.Application.Conversation.Contracts;

public sealed record DsrConversationExportDto(
    Guid Id,
    string Title,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<DsrMessageExportDto> Messages);
