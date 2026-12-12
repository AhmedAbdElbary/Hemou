using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace Hemou.Infrastructure.Resilience;

public sealed class HemouResiliencePipelines
{
    public HemouResiliencePipelines(IOptions<ResilienceOptions> options)
    {
        var opts = options.Value;
        EmbeddingPipeline = BuildPipeline(opts);
        ChatPipeline = BuildPipeline(opts);
    }

    public ResiliencePipeline EmbeddingPipeline { get; }
    public ResiliencePipeline ChatPipeline { get; }

    private static ResiliencePipeline BuildPipeline(ResilienceOptions opts)
    {
        var builder = new ResiliencePipelineBuilder();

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

        return builder.Build();
    }
}
