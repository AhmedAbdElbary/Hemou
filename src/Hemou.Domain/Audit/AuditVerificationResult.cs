namespace Hemou.Domain.Audit;

public sealed record AuditVerificationResult(
    AuditChainStatus Status,
    string Message,
    long CheckedEntries,
    int MissingPayloads,
    long? BrokenAtSequence = null);
