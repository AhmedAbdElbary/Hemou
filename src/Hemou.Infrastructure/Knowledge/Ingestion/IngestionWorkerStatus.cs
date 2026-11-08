namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class IngestionWorkerStatus
{
    public bool IsEnabled { get; private set; }
    public bool IsRunning { get; private set; }
    public DateTimeOffset? LastLoopHeartbeatUtc { get; private set; }

    public void SetEnabled(bool enabled) => IsEnabled = enabled;

    public void RecordLoopHeartbeat(bool running = true)
    {
        IsRunning = running;
        LastLoopHeartbeatUtc = DateTimeOffset.UtcNow;
    }

    public void MarkStopped() => IsRunning = false;
}
