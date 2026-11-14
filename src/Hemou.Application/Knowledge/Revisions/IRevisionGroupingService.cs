using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge.Revisions;

public interface IRevisionGroupingService
{
    string? ComputeIdentityKey(string documentType, IReadOnlyDictionary<string, string> metadata);

    string? ComputeIdentityKey(string documentType, string? identifier);

    Task AcquireRevisionLocksAsync(
        Document document,
        string? candidateIdentityKey,
        CancellationToken cancellationToken = default);

    Task<bool> GroupAndSyncRevisionAsync(
        Document document,
        CancellationToken cancellationToken = default);

    Task RecomputeGroupAfterDeletionAsync(
        Guid revisionGroupId,
        Guid deletedDocumentId,
        CancellationToken cancellationToken = default);
}
