namespace Hemou.Domain.Knowledge;

public enum IngestionJobStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    DeadLettered
}
