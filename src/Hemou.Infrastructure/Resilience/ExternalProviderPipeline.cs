using System.Threading.RateLimiting;
using Polly;

namespace Hemou.Infrastructure.Resilience;

/// <summary>
/// A per-provider resilience pipeline together with the rate limiter it owns.
/// Disposing releases the limiter (and its replenishment timer).
/// </summary>
public sealed class ExternalProviderPipeline(ResiliencePipeline pipeline, RateLimiter? rateLimiter) : IDisposable
{
    public ResiliencePipeline Pipeline { get; } = pipeline;

    public RateLimiter? RateLimiter { get; } = rateLimiter;

    public void Dispose() => RateLimiter?.Dispose();
}
