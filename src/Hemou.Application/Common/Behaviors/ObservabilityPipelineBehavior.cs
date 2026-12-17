using System.Diagnostics;
using System.Diagnostics.Metrics;
using Mediator;

namespace Hemou.Application.Common.Behaviors;

public sealed class ObservabilityPipelineBehavior<TMessage, TResponse>
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    private static readonly ActivitySource ActivitySource = new(ObservabilityConstants.ActivitySourceName);
    private static readonly Meter Meter = new(ObservabilityConstants.MeterName);
    private static readonly Counter<long> RequestCounter = Meter.CreateCounter<long>("hemou.mediator.requests");
    private static readonly Histogram<double> RequestDurationMs = Meter.CreateHistogram<double>("hemou.mediator.duration_ms");

    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        var messageName = typeof(TMessage).Name;
        using var activity = ActivitySource.StartActivity($"mediator.{messageName}", ActivityKind.Internal);
        activity?.SetTag("hemou.message.type", messageName);
        if (activity is not null)
            activity.SetTag("hemou.correlation_id", activity.TraceId.ToString());

        var sw = Stopwatch.StartNew();
        var status = "ok";
        try
        {
            return await next(message, cancellationToken);
        }
        catch (Exception ex)
        {
            status = "error";
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            throw;
        }
        finally
        {
            sw.Stop();
            var tags = new TagList
            {
                { "message_type", messageName },
                { "status", status }
            };
            RequestCounter.Add(1, tags);
            RequestDurationMs.Record(sw.Elapsed.TotalMilliseconds, tags);
        }
    }
}
