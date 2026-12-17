using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Knowledge.Review;

public sealed class EfReviewItemRepository(HemouWriteDbContext dbContext) : IReviewItemRepository
{
    public async Task<ReviewItem?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<ReviewItem>().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<bool> ExistsPendingAsync(
        Guid documentId,
        string? fieldName,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var normalizedField = string.IsNullOrWhiteSpace(fieldName) ? null : fieldName.Trim();
        return await dbContext.Set<ReviewItem>().AnyAsync(
            r => r.DocumentId == documentId &&
                 r.Status == ReviewStatus.Pending &&
                 r.FieldName == normalizedField &&
                 r.Reason == reason,
            cancellationToken);
    }

    public async Task<bool> HasOtherPendingAsync(
        Guid documentId,
        Guid excludeReviewItemId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<ReviewItem>().AnyAsync(
            r => r.DocumentId == documentId &&
                 r.Status == ReviewStatus.Pending &&
                 r.Id != excludeReviewItemId,
            cancellationToken);

    public void Add(ReviewItem item) =>
        dbContext.Set<ReviewItem>().Add(item);
}
