namespace Hemou.Api.Endpoints;

public sealed record DataSubjectRequestResponse(
    Guid Id,
    string Type,
    string SubjectId,
    string Status,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    string? FailureReason,
    IReadOnlyList<string> CompletedSteps);
