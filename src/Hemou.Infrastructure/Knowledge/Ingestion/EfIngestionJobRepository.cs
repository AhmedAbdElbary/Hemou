using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class EfIngestionJobRepository(HemouWriteDbContext dbContext) : IIngestionJobRepository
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
                       requested_at, started_at, heartbeat_at, completed_at, claimed_by, error_message, version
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

        job.Claim(workerId, now);
        await dbContext.SaveChangesAsync(cancellationToken);
        return job;
    }

    public void Add(IngestionJob job) =>
        dbContext.Set<IngestionJob>().Add(job);
}
