using Hemou.Domain.Knowledge;

namespace Hemou.Domain.Tests;

public sealed class IngestionJobTests
{
    [Fact]
    public void IllegalTransitions_ThrowInvalidOperationException()
    {
        var job = IngestionJob.Create(Guid.NewGuid(), "docs-dev", IngestionJobKind.FullSync);

        Assert.Throws<InvalidOperationException>(() => job.Complete());
        Assert.Throws<InvalidOperationException>(() => job.RecordProcessed());
        Assert.Throws<InvalidOperationException>(() => job.Requeue());

        job.Claim("worker-1");
        Assert.Throws<InvalidOperationException>(() => job.Claim("worker-2"));
        Assert.Throws<InvalidOperationException>(() => job.Heartbeat("worker-2"));

        job.Complete();
        Assert.Throws<InvalidOperationException>(() => job.Fail("late"));
        Assert.Throws<InvalidOperationException>(() => job.RecordSkipped());
    }

    [Fact]
    public void Counters_AreMonotonicAndRejectNegativeIncrements()
    {
        var job = IngestionJob.Create(Guid.NewGuid(), "docs-dev", IngestionJobKind.FullSync);
        job.Claim("worker-1");

        job.RecordDiscovered(5);
        job.RecordProcessed(2);
        job.RecordSkipped(1);
        job.RecordFailed(1);
        job.RecordDeleted(1);
        job.RecordEmbeddingCalls(3);

        Assert.Equal(5, job.Discovered);
        Assert.Equal(2, job.Processed);
        Assert.Equal(1, job.Skipped);
        Assert.Equal(1, job.Failed);
        Assert.Equal(1, job.Deleted);
        Assert.Equal(3, job.EmbeddingCalls);

        Assert.Throws<ArgumentOutOfRangeException>(() => job.RecordDiscovered(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => job.RecordProcessed(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => job.RecordEmbeddingCalls(-1));
    }

    [Fact]
    public void FailOrDeadLetter_TransitionsToDeadLettered_WhenRetryCountReachesMax()
    {
        var job = IngestionJob.Create(Guid.NewGuid(), "docs-dev", IngestionJobKind.FullSync);
        job.Claim("worker-1");

        job.FailOrDeadLetter("Transient failure 1", maxJobRetries: 2);
        Assert.Equal(IngestionJobStatus.Failed, job.Status);
        Assert.Equal(1, job.RetryCount);

        job.DeadLetter("Manual dead-letter");
        Assert.Equal(IngestionJobStatus.DeadLettered, job.Status);

        var job2 = IngestionJob.Create(Guid.NewGuid(), "docs-dev", IngestionJobKind.FullSync);
        job2.Claim("worker-1");
        job2.FailOrDeadLetter("Fatal failure", maxJobRetries: 1);
        Assert.Equal(IngestionJobStatus.DeadLettered, job2.Status);
        Assert.Equal(1, job2.RetryCount);
        Assert.NotNull(job2.CompletedAtUtc);
    }
}
