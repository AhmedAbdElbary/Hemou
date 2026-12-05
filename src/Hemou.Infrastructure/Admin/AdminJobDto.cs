namespace Hemou.Infrastructure.Admin;

public sealed record AdminJobDto(
    Guid Id,
    string Source,
    string Kind,
    string Status,
    int RetryCount,
    int Discovered,
    int Processed,
    int Failed,
    string? ErrorMessage,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset? CompletedAtUtc);
