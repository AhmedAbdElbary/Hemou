namespace Hemou.Application.SoftwareKnowledge;

public sealed record SyncRepositoryContractsOutcome(
    int IndexedCount,
    int RemovedCount,
    int AclUpdatedCount,
    int FailedCount);