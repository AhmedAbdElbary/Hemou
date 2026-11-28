using Hemou.SharedKernel;

namespace Hemou.Domain.Audit;

public sealed class AuditEntry : AggregateRoot<AuditEntryId>
{
    public const string GenesisActor = "system:genesis";
    public const string GenesisActionType = "Genesis";
    public const string GenesisResourceId = "audit:genesis";

    public static readonly DateTimeOffset GenesisOccurredAtUtc =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private AuditEntry(
        AuditEntryId id,
        long sequenceNumber,
        DateTimeOffset occurredAtUtc,
        string actorPrincipal,
        string actionType,
        string correlationId,
        string resourceId,
        Guid? sourceEventId,
        ChainHash payloadDigest,
        ChainHash prevHash,
        ChainHash entryHash,
        int chainVersion)
        : base(id)
    {
        SequenceNumber = sequenceNumber;
        OccurredAtUtc = occurredAtUtc;
        ActorPrincipal = actorPrincipal;
        ActionType = actionType;
        CorrelationId = correlationId;
        ResourceId = resourceId;
        SourceEventId = sourceEventId;
        PayloadDigest = payloadDigest;
        PrevHash = prevHash;
        EntryHash = entryHash;
        ChainVersion = chainVersion;
    }

    public long SequenceNumber { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public string ActorPrincipal { get; }
    public string ActionType { get; }
    public string CorrelationId { get; }
    public string ResourceId { get; }
    public Guid? SourceEventId { get; }
    public ChainHash PayloadDigest { get; }
    public ChainHash PrevHash { get; }
    public ChainHash EntryHash { get; }
    public int ChainVersion { get; }

    public static AuditEntry CreateGenesis()
    {
        var id = Guid.Empty;
        var payloadDigest = AuditCanonicalSerializer.ComputePayloadDigest("{}");
        var entryHash = AuditCanonicalSerializer.ComputeEntryHash(
            AuditCanonicalSerializer.CurrentChainVersion,
            0,
            id,
            GenesisOccurredAtUtc,
            GenesisActor,
            GenesisActionType,
            id.ToString("D"),
            GenesisResourceId,
            null,
            payloadDigest,
            ChainHash.Zero);

        return new AuditEntry(
            new AuditEntryId(id),
            0,
            GenesisOccurredAtUtc,
            GenesisActor,
            GenesisActionType,
            id.ToString("D"),
            GenesisResourceId,
            null,
            payloadDigest,
            ChainHash.Zero,
            entryHash,
            AuditCanonicalSerializer.CurrentChainVersion);
    }

    public static AuditEntry AppendNext(
        long sequenceNumber,
        AuditEntryId id,
        DateTimeOffset occurredAtUtc,
        string actorPrincipal,
        string actionType,
        string correlationId,
        string resourceId,
        Guid? sourceEventId,
        ChainHash payloadDigest,
        ChainHash prevHash,
        int purgedCount = 0)
    {
        if (sequenceNumber <= 0)
            throw new ArgumentOutOfRangeException(nameof(sequenceNumber), "Appended audit entries must have sequence_number > 0.");
        if (id.Value == Guid.Empty)
            throw new ArgumentException("AuditEntryId cannot be empty.", nameof(id));
        if (string.IsNullOrWhiteSpace(actorPrincipal))
            throw new ArgumentException("ActorPrincipal is required.", nameof(actorPrincipal));
        if (string.IsNullOrWhiteSpace(actionType))
            throw new ArgumentException("ActionType is required.", nameof(actionType));
        if (string.IsNullOrWhiteSpace(correlationId))
            throw new ArgumentException("CorrelationId is required.", nameof(correlationId));
        if (string.IsNullOrWhiteSpace(resourceId))
            throw new ArgumentException("ResourceId is required.", nameof(resourceId));

        var utc = occurredAtUtc.ToUniversalTime();
        var truncatedTicks = utc.Ticks - (utc.Ticks % 10);
        var normalizedTime = new DateTimeOffset(truncatedTicks, TimeSpan.Zero);

        var entryHash = AuditCanonicalSerializer.ComputeEntryHash(
            AuditCanonicalSerializer.CurrentChainVersion,
            sequenceNumber,
            id.Value,
            normalizedTime,
            actorPrincipal,
            actionType,
            correlationId,
            resourceId,
            sourceEventId,
            payloadDigest,
            prevHash);

        var entry = new AuditEntry(
            id,
            sequenceNumber,
            normalizedTime,
            actorPrincipal,
            actionType,
            correlationId,
            resourceId,
            sourceEventId,
            payloadDigest,
            prevHash,
            entryHash,
            AuditCanonicalSerializer.CurrentChainVersion);

        if (string.Equals(actionType, "RetentionPayloadPurged", StringComparison.Ordinal))
            entry.RaiseDomainEvent(new RetentionPayloadPurged(id.Value, sequenceNumber, purgedCount, normalizedTime));
        else
            entry.RaiseDomainEvent(new AuditEntryAppended(id.Value, sequenceNumber, actionType, normalizedTime));

        return entry;
    }

    public static AuditEntry Rehydrate(
        AuditEntryId id,
        long sequenceNumber,
        DateTimeOffset occurredAtUtc,
        string actorPrincipal,
        string actionType,
        string correlationId,
        string resourceId,
        Guid? sourceEventId,
        ChainHash payloadDigest,
        ChainHash prevHash,
        ChainHash entryHash,
        int chainVersion) =>
        new(
            id,
            sequenceNumber,
            occurredAtUtc,
            actorPrincipal,
            actionType,
            correlationId,
            resourceId,
            sourceEventId,
            payloadDigest,
            prevHash,
            entryHash,
            chainVersion);
}
