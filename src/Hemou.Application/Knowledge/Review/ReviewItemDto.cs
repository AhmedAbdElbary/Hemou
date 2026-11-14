namespace Hemou.Application.Knowledge.Review;

public sealed record ReviewItemDto(
    Guid Id,
    Guid DocumentId,
    string DocumentTitle,
    string FileName,
    string DocumentType,
    string? FieldName,
    string Reason,
    string Status,
    string? Reviewer,
    string? Decision,
    string? DecisionNote,
    string? CorrectedValue,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ResolvedAtUtc);
