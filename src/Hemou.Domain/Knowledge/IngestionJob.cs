using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed class IngestionJob : AggregateRoot<Guid>
{
    private IngestionJob() : base(Guid.Empty)
    {
        Source = string.Empty;
    }

    private IngestionJob(
        Guid id,
        string source,
        IngestionJobKind kind,
        DateTimeOffset requestedAtUtc,
        string? createdBy = null,
        Guid? targetDocumentId = null) : base(id)
    {
        Source = source;
        Kind = kind;
        Status = IngestionJobStatus.Queued;
        RequestedAtUtc = requestedAtUtc;
        CreatedBy = createdBy;
        TargetDocumentId = targetDocumentId;
        Version = 1;
    }

    public string Source { get; private set; }
    public IngestionJobKind Kind { get; private set; }
    public IngestionJobStatus Status { get; private set; }
    public int Discovered { get; private set; }
    public int Processed { get; private set; }
    public int Skipped { get; private set; }
    public int Failed { get; private set; }
    public int Deleted { get; private set; }
    public int EmbeddingCalls { get; private set; }
    public DateTimeOffset RequestedAtUtc { get; private set; }
    public DateTimeOffset? StartedAtUtc { get; private set; }
    public DateTimeOffset? HeartbeatAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public string? ClaimedBy { get; private set; }
    public Guid? LeaseToken { get; private set; }
    public string? ErrorMessage { get; private set; }
    public string? CreatedBy { get; private set; }
    public Guid? TargetDocumentId { get; private set; }
    public int RetryCount { get; private set; }
    public int Version { get; private set; }

    public static IngestionJob Create(
        Guid id,
        string source,
        IngestionJobKind kind,
        DateTimeOffset? nowUtc = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Job Id cannot be empty.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        return new IngestionJob(id, source.Trim(), kind, nowUtc ?? DateTimeOffset.UtcNow);
    }

    public static IngestionJob CreateSingleDocument(
        Guid id,
        string source,
        Guid targetDocumentId,
        string createdBy,
        DateTimeOffset? nowUtc = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Job Id cannot be empty.", nameof(id));
        if (targetDocumentId == Guid.Empty)
            throw new ArgumentException("TargetDocumentId cannot be empty.", nameof(targetDocumentId));
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);

        return new IngestionJob(
            id,
            source.Trim(),
            IngestionJobKind.SingleDocument,
            nowUtc ?? DateTimeOffset.UtcNow,
            createdBy.Trim(),
            targetDocumentId);
    }

    public void Claim(string workerId, DateTimeOffset? nowUtc = null, Guid? leaseToken = null)
    {
        if (Status != IngestionJobStatus.Queued)
            throw new InvalidOperationException($"Cannot claim job in status {Status}.");
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        Status = IngestionJobStatus.Running;
        ClaimedBy = workerId.Trim();
        LeaseToken = leaseToken ?? Guid.NewGuid();
        StartedAtUtc ??= now;
        HeartbeatAtUtc = now;
        Version++;
    }

    public void Requeue(DateTimeOffset? nowUtc = null)
    {
        if (Status != IngestionJobStatus.Running)
            throw new InvalidOperationException($"Cannot requeue job in status {Status}.");

        Status = IngestionJobStatus.Queued;
        ClaimedBy = null;
        LeaseToken = null;
        HeartbeatAtUtc = null;
        // Per-attempt counter semantics: reset counters on reclaim so counters reflect the active attempt.
        Discovered = 0;
        Processed = 0;
        Skipped = 0;
        Failed = 0;
        Deleted = 0;
        EmbeddingCalls = 0;
        Version++;
        _ = nowUtc;
    }

    public void Heartbeat(string workerId, DateTimeOffset? nowUtc = null)
    {
        EnsureRunning(workerId);
        HeartbeatAtUtc = nowUtc ?? DateTimeOffset.UtcNow;
        Version++;
    }

    public void RecordDiscovered(int delta)
    {
        EnsureRunning();
        ValidateNonNegativeDelta(delta, nameof(delta));
        Discovered += delta;
        Version++;
    }

    public void RecordProcessed(int delta = 1)
    {
        EnsureRunning();
        ValidateNonNegativeDelta(delta, nameof(delta));
        Processed += delta;
        Version++;
    }

    public void RecordSkipped(int delta = 1)
    {
        EnsureRunning();
        ValidateNonNegativeDelta(delta, nameof(delta));
        Skipped += delta;
        Version++;
    }

    public void RecordFailed(int delta = 1)
    {
        EnsureRunning();
        ValidateNonNegativeDelta(delta, nameof(delta));
        Failed += delta;
        Version++;
    }

    public void RecordDeleted(int delta = 1)
    {
        EnsureRunning();
        ValidateNonNegativeDelta(delta, nameof(delta));
        Deleted += delta;
        Version++;
    }

    public void RecordEmbeddingCalls(int delta)
    {
        EnsureRunning();
        ValidateNonNegativeDelta(delta, nameof(delta));
        EmbeddingCalls += delta;
        Version++;
    }

    public void Complete(DateTimeOffset? nowUtc = null)
    {
        EnsureRunning();
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        Status = IngestionJobStatus.Completed;
        CompletedAtUtc = now;
        HeartbeatAtUtc = now;
        Version++;
        RaiseDomainEvent(new IngestionJobCompleted(Id, Source, Kind, Status, now));
    }

    public void Fail(string safeMessage, DateTimeOffset? nowUtc = null)
    {
        EnsureRunning();
        ArgumentException.ThrowIfNullOrWhiteSpace(safeMessage);

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        Status = IngestionJobStatus.Failed;
        ErrorMessage = safeMessage.Trim();
        CompletedAtUtc = now;
        HeartbeatAtUtc = now;
        Version++;
        RaiseDomainEvent(new IngestionJobCompleted(Id, Source, Kind, Status, now));
    }

    public void FailOrDeadLetter(string safeMessage, int maxJobRetries, DateTimeOffset? nowUtc = null)
    {
        EnsureRunning();
        ArgumentException.ThrowIfNullOrWhiteSpace(safeMessage);
        if (maxJobRetries < 0)
            throw new ArgumentOutOfRangeException(nameof(maxJobRetries), "MaxJobRetries cannot be negative.");

        RetryCount++;
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        Status = RetryCount >= maxJobRetries
            ? IngestionJobStatus.DeadLettered
            : IngestionJobStatus.Failed;
        ErrorMessage = safeMessage.Trim();
        CompletedAtUtc = now;
        HeartbeatAtUtc = now;
        Version++;
        RaiseDomainEvent(new IngestionJobCompleted(Id, Source, Kind, Status, now));
    }

    public void DeadLetter(string safeMessage, DateTimeOffset? nowUtc = null)
    {
        if (Status is not (IngestionJobStatus.Running or IngestionJobStatus.Failed))
            throw new InvalidOperationException($"Cannot dead-letter job in status {Status}.");
        ArgumentException.ThrowIfNullOrWhiteSpace(safeMessage);

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        Status = IngestionJobStatus.DeadLettered;
        ErrorMessage = safeMessage.Trim();
        CompletedAtUtc = now;
        HeartbeatAtUtc = now;
        Version++;
        RaiseDomainEvent(new IngestionJobCompleted(Id, Source, Kind, Status, now));
    }

    private void EnsureRunning(string? workerId = null)
    {
        if (Status != IngestionJobStatus.Running)
            throw new InvalidOperationException($"Operation requires Running status, but job is {Status}.");

        if (workerId is not null && !string.Equals(ClaimedBy, workerId, StringComparison.Ordinal))
            throw new InvalidOperationException($"Job is claimed by '{ClaimedBy}', not '{workerId}'.");
    }

    private static void ValidateNonNegativeDelta(int delta, string paramName)
    {
        if (delta < 0)
            throw new ArgumentOutOfRangeException(paramName, "Counter increment cannot be negative.");
    }
}
