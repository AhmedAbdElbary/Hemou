namespace Hemou.Application.Knowledge.Queries;

public sealed record IngestionJobDto(
    Guid Id,
    string Source,
    string Kind,
    string Status,
    int Discovered,
    int Processed,
    int Skipped,
    int Failed,
    int Deleted,
    int EmbeddingCalls,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? HeartbeatAtUtc,
    DateTimeOffset? CompletedAtUtc,
    string? ErrorMessage,
    string? CreatedBy = null);
