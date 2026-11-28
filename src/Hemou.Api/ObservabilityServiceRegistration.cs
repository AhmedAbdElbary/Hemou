using Hemou.Application.Common.Behaviors;
using Hemou.Infrastructure.Observability;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Hemou.Api;

public static class ObservabilityServiceRegistration
{
    public static IServiceCollection AddHemouObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ObservabilityOptions>()
            .Bind(configuration.GetSection(ObservabilityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var opts = configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>()
            ?? new ObservabilityOptions();

        services.AddOpenTelemetry()
            .ConfigureResource(rb => rb.AddService(opts.ServiceName))
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new TraceIdRatioBasedSampler(opts.SampleRatio))
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource(ObservabilityConstants.ActivitySourceName)
                    .AddSource(ObservabilityConstants.NpgsqlActivitySourceName)
                    .AddSource(ObservabilityConstants.GenAiActivitySourceName)
                    .AddProcessor<SensitiveDataScrubbingProcessor>();

                if (!string.IsNullOrWhiteSpace(opts.OtlpEndpoint))
                {
                    tracing.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(opts.OtlpEndpoint));
                }

                if (opts.EnableConsoleExporter)
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddMeter(ObservabilityConstants.MeterName)
                    .AddMeter(ObservabilityConstants.GenAiActivitySourceName);

                if (!string.IsNullOrWhiteSpace(opts.OtlpEndpoint))
                {
                    metrics.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(opts.OtlpEndpoint));
                }

                if (opts.EnableConsoleExporter)
                {
                    metrics.AddConsoleExporter();
                }
            });

        return services;
    }
}
