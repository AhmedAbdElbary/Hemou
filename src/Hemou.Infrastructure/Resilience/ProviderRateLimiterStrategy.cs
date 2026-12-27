using System.Threading.RateLimiting;
using Polly;

namespace Hemou.Infrastructure.Resilience;

internal sealed class ProviderRateLimiterStrategy(RateLimiter limiter) : ResilienceStrategy
{
    protected override async ValueTask<Outcome<TResult>> ExecuteCore<TResult, TState>(
        Func<ResilienceContext, TState, ValueTask<Outcome<TResult>>> callback,
        ResilienceContext context,
        TState state)
    {
        using var lease = await limiter.AcquireAsync(1, context.CancellationToken);
        if (!lease.IsAcquired)
        {
            return Outcome.FromException<TResult>(
                new RateLimitRejectedException("External AI provider rate limit (max_requests_per_minute) exceeded."));
        }

        return await callback(context, state);
    }
}
