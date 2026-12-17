namespace Hemou.Domain.Workflow;

public interface IApprovalRequestRepository
{
    Task<ApprovalRequest?> GetByIdAsync(ApprovalId id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApprovalRequest>> ListByStatusAsync(ApprovalStatus status, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApprovalRequest>> ListTransitionedSinceAsync(
        DateTimeOffset cursorUtc,
        Guid cursorId,
        int batchSize,
        CancellationToken cancellationToken = default);
    Task AddAsync(ApprovalRequest request, CancellationToken cancellationToken = default);
    Task<bool> TryClaimAsync(ApprovalRequest request, int expectedRowVersion, CancellationToken cancellationToken = default);
    Task UpdateAsync(ApprovalRequest request, CancellationToken cancellationToken = default);
}
