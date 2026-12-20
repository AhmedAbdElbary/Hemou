namespace Hemou.Application.Identity.Privacy;

public sealed record DataSubjectRequestDto(
    Guid Id,
    string Type,
    string SubjectId,
    string Status,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    string? FailureReason,
    IReadOnlyList<string> CompletedSteps);
