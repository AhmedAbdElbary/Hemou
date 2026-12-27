using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace Hemou.Infrastructure.Resilience;

public sealed class HemouResiliencePipelines
{
    private readonly ResilienceOptions _options;

    public HemouResiliencePipelines(IOptions<ResilienceOptions> options)
    {
        _options = options.Value;
        EmbeddingPipeline = BuildPipeline(_options);
        ChatPipeline = BuildPipeline(_options);
    }

    public ResiliencePipeline EmbeddingPipeline { get; }
    public ResiliencePipeline ChatPipeline { get; }

    public ExternalProviderPipeline CreateExternalProviderPipeline(int? maxRequestsPerMinute = null)
    {
        var builder = new ResiliencePipelineBuilder();
        FixedWindowRateLimiter? limiter = null;

        if (maxRequestsPerMinute is > 0)
        {
            limiter = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            {
                PermitLimit = maxRequestsPerMinute.Value,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
            builder.AddStrategy(_ => new ProviderRateLimiterStrategy(limiter));
        }

        ConfigureCoreStrategies(builder, _options);
        return new ExternalProviderPipeline(builder.Build(), limiter);
    }

    private static ResiliencePipeline BuildPipeline(ResilienceOptions opts)
    {
        var builder = new ResiliencePipelineBuilder();
        ConfigureCoreStrategies(builder, opts);
        return builder.Build();
    }

    private static void ConfigureCoreStrategies(ResiliencePipelineBuilder builder, ResilienceOptions opts)
    {
        if (opts.RetryCount > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = opts.RetryCount,
                Delay = TimeSpan.FromMilliseconds(opts.BaseDelayMs),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = new PredicateBuilder()
                    .Handle<HttpRequestException>()
                    .Handle<TimeoutRejectedException>()
                    .Handle<IOException>()
            });
        }

        builder.AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            FailureRatio = opts.CircuitBreakerFailureRatio,
            SamplingDuration = TimeSpan.FromSeconds(30),
            MinimumThroughput = 3,
            BreakDuration = TimeSpan.FromSeconds(opts.BreakDurationSeconds),
            ShouldHandle = new PredicateBuilder()
                .Handle<HttpRequestException>()
                .Handle<TimeoutRejectedException>()
                .Handle<IOException>()
        });

        builder.AddTimeout(new TimeoutStrategyOptions
        {
            Timeout = TimeSpan.FromSeconds(opts.RequestTimeoutSeconds)
        });
    }
}
