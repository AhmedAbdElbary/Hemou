namespace Hemou.Application.Knowledge.Queries;

public sealed record RevisionHistoryEntryDto(
    Guid DocumentId,
    string Title,
    string FileName,
    string? RevisionLabel,
    string Status,
    bool IsCurrentRevision,
    DateTimeOffset CreatedAtUtc);
