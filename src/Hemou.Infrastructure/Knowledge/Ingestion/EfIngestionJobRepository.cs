using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class EfIngestionJobRepository(
    HemouWriteDbContext dbContext,
    IOptions<IngestionOptions>? ingestionOptions = null) : IIngestionJobRepository
{
    public async Task<IngestionJob?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<IngestionJob>()
            .FirstOrDefaultAsync(j => j.Id == id, cancellationToken);

    public async Task<bool> HasActiveJobForSourceAsync(string source, CancellationToken cancellationToken = default) =>
        await dbContext.Set<IngestionJob>()
            .AnyAsync(j => j.Source == source &&
                           (j.Status == IngestionJobStatus.Queued || j.Status == IngestionJobStatus.Running),
                cancellationToken);

    public async Task<IngestionJob?> TryClaimNextAsync(
        string workerId,
        TimeSpan staleTimeout,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var staleCutoff = now - staleTimeout;

        var job = await dbContext.Set<IngestionJob>()
            .FromSqlInterpolated(
                $"""
                SELECT id, source, kind, status, discovered, processed, skipped, failed, deleted, embedding_calls,
                       requested_at, started_at, heartbeat_at, completed_at, claimed_by, lease_token, error_message,
                       created_by, target_document_id, retry_count, version
                FROM knowledge.ingestion_jobs
                WHERE status = 'Queued'
                   OR (status = 'Running' AND heartbeat_at < {staleCutoff})
                ORDER BY requested_at
                FOR UPDATE SKIP LOCKED
                LIMIT 1
                """)
            .FirstOrDefaultAsync(cancellationToken);

        if (job is null)
            return null;

        if (job.Status == IngestionJobStatus.Running)
            job.Requeue(now);

        job.Claim(workerId, now, Guid.NewGuid());
        await dbContext.SaveChangesAsync(cancellationToken);
        return job;
    }

    public async Task<bool> TryRenewLeaseAsync(
        Guid jobId,
        Guid leaseToken,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE knowledge.ingestion_jobs
            SET heartbeat_at = {nowUtc},
                version = version + 1
            WHERE id = {jobId}
              AND lease_token = {leaseToken}
              AND status = 'Running';
            """,
            cancellationToken);

        return affected == 1;
    }

    public async Task<bool> VerifyLeaseInTransactionAsync(
        Guid jobId,
        Guid leaseToken,
        CancellationToken cancellationToken = default)
    {
        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE knowledge.ingestion_jobs
            SET version = version
            WHERE id = {jobId}
              AND lease_token = {leaseToken}
              AND status = 'Running';
            """,
            cancellationToken);

        return affected == 1;
    }

    public async Task<bool> TryUpdateProgressAsync(
        Guid jobId,
        Guid leaseToken,
        int discoveredDelta,
        int processedDelta,
        int skippedDelta,
        int failedDelta,
        int deletedDelta,
        int embeddingCallsDelta,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE knowledge.ingestion_jobs
            SET discovered = discovered + {discoveredDelta},
                processed = processed + {processedDelta},
                skipped = skipped + {skippedDelta},
                failed = failed + {failedDelta},
                deleted = deleted + {deletedDelta},
                embedding_calls = embedding_calls + {embeddingCallsDelta},
                heartbeat_at = {nowUtc},
                version = version + 1
            WHERE id = {jobId}
              AND lease_token = {leaseToken}
              AND status = 'Running';
            """,
            cancellationToken);

        return affected == 1;
    }

    public async Task<bool> TryCompleteAsync(
        Guid jobId,
        Guid leaseToken,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE knowledge.ingestion_jobs
            SET status = 'Completed',
                completed_at = {nowUtc},
                heartbeat_at = {nowUtc},
                version = version + 1
            WHERE id = {jobId}
              AND lease_token = {leaseToken}
              AND status = 'Running';
            """,
            cancellationToken);

        return affected == 1;
    }

    public async Task<bool> TryFailAsync(
        Guid jobId,
        Guid leaseToken,
        string safeMessage,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var maxRetries = ingestionOptions?.Value.MaxJobRetries ?? 3;
        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE knowledge.ingestion_jobs
            SET retry_count = retry_count + 1,
                status = CASE WHEN retry_count + 1 >= {maxRetries} THEN 'DeadLettered' ELSE 'Failed' END,
                error_message = {safeMessage},
                completed_at = {nowUtc},
                heartbeat_at = {nowUtc},
                version = version + 1
            WHERE id = {jobId}
              AND lease_token = {leaseToken}
              AND status = 'Running';
            """,
            cancellationToken);

        return affected == 1;
    }

    public void Add(IngestionJob job) =>
        dbContext.Set<IngestionJob>().Add(job);
}
