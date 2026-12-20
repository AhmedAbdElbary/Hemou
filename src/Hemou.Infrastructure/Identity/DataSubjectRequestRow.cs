namespace Hemou.Infrastructure.Identity;

internal sealed class DataSubjectRequestRow
{
    public Guid Id { get; init; }
    public string RequestType { get; init; } = string.Empty;
    public string SubjectId { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string RequestedBy { get; init; } = string.Empty;
    public DateTimeOffset RequestedAtUtc { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
    public string? FailureReason { get; init; }
    public string[]? CompletedSteps { get; init; }
}
