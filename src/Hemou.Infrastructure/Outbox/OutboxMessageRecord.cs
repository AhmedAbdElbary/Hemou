namespace Hemou.Infrastructure.Outbox;

public sealed class OutboxMessageRecord
{
    public OutboxMessageRecord()
    {
    }

    public OutboxMessageRecord(
        long id,
        Guid eventId,
        DateTimeOffset occurredAtUtc,
        string eventType,
        int schemaVersion,
        string payloadJson,
        string? correlationId,
        int attemptCount)
    {
        Id = id;
        EventId = eventId;
        OccurredAtUtc = occurredAtUtc;
        EventType = eventType;
        SchemaVersion = schemaVersion;
        PayloadJson = payloadJson;
        CorrelationId = correlationId;
        AttemptCount = attemptCount;
    }

    public long Id { get; init; }
    public Guid EventId { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
    public string EventType { get; init; } = string.Empty;
    public int SchemaVersion { get; init; }
    public string PayloadJson { get; init; } = "{}";
    public string? CorrelationId { get; init; }
    public int AttemptCount { get; init; }
}
