namespace Hemou.Domain.Knowledge.Review;

public interface IReviewItemRepository
{
    Task<ReviewItem?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExistsPendingAsync(
        Guid documentId,
        string? fieldName,
        string reason,
        CancellationToken cancellationToken = default);

    Task<bool> HasOtherPendingAsync(
        Guid documentId,
        Guid excludeReviewItemId,
        CancellationToken cancellationToken = default);

    void Add(ReviewItem item);
}
