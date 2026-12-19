namespace Hemou.Infrastructure.Observability;

internal sealed record OpsQueueCounts(long PendingOutbox, long PendingJobs);
