namespace Hemou.Infrastructure.Knowledge.Queries;

internal sealed class IngestionJobRow
{
    public Guid Id { get; init; }
    public string Source { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int Discovered { get; init; }
    public int Processed { get; init; }
    public int Skipped { get; init; }
    public int Failed { get; init; }
    public int Deleted { get; init; }
    public int EmbeddingCalls { get; init; }
    public DateTime RequestedAtUtc { get; init; }
    public DateTime? StartedAtUtc { get; init; }
    public DateTime? HeartbeatAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public string? ErrorMessage { get; init; }
    public string? CreatedBy { get; init; }
}
