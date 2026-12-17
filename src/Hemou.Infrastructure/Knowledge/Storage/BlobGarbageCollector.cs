using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Storage;

public sealed class BlobGarbageCollector(
    HemouWriteDbContext dbContext,
    IUnitOfWork unitOfWork,
    IBlobStore blobStore,
    IOptions<BlobStoreOptions> options,
    ILogger<BlobGarbageCollector> logger)
{
    public async Task<int> CollectAsync(CancellationToken cancellationToken = default)
    {
        var batchSize = options.Value.GcBatchSize;
        var deletedHashes = new List<BlobHash>();

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var candidates = await dbContext.Set<StoredBlob>()
                .FromSqlInterpolated(
                    $"""
                    SELECT hash, size_bytes, mime_type, reference_count, created_at, updated_at
                    FROM knowledge.blobs
                    WHERE reference_count = 0
                    ORDER BY updated_at
                    LIMIT {batchSize}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken);

            foreach (var blob in candidates)
            {
                if (blob.EnsureCanBeDeleted().IsFailure)
                    continue;

                dbContext.Set<StoredBlob>().Remove(blob);
                deletedHashes.Add(blob.Id);
            }

            if (deletedHashes.Count > 0)
                await dbContext.SaveChangesAsync(cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }

        foreach (var hash in deletedHashes)
        {
            try
            {
                await blobStore.DeleteAsync(hash, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete blob bytes for {BlobHash} after DB commit.", hash.Value);
            }
        }

        return deletedHashes.Count;
    }
}
