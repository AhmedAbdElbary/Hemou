using System.Collections.Concurrent;
using Hemou.Application.Workflow;

namespace Hemou.Infrastructure.Workflow;

public sealed class SlidingWindowUserToolRateLimiter(IToolsSettingsProvider settingsProvider)
    : IUserToolRateLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _buckets = new(StringComparer.Ordinal);

    public bool TryAcquire(string userSubject)
    {
        var key = string.IsNullOrWhiteSpace(userSubject) ? "anonymous" : userSubject.Trim();
        var limit = settingsProvider.GetSettings().RateLimitPerMinute;
        var now = DateTimeOffset.UtcNow;
        var cutoff = now - Window;

        var queue = _buckets.GetOrAdd(key, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && queue.Peek() < cutoff)
                queue.Dequeue();

            if (queue.Count >= limit)
                return false;

            queue.Enqueue(now);
            return true;
        }
    }
}
