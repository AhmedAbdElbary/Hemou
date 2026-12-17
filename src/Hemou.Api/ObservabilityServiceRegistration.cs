using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common.Behaviors;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Observability;
using OpenTelemetry.Logs;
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
        var runtimeRole = RuntimeOptions.ResolveOrGetRegistered(services, configuration).Role;
        var roleTag = runtimeRole.ToString().ToLowerInvariant();
        var configuredServiceName = configuration[$"{ObservabilityOptions.SectionName}:{nameof(ObservabilityOptions.ServiceName)}"];
        var defaultServiceName = runtimeRole == RuntimeRole.Worker ? "hemou-worker" : "hemou-api";

        services.AddOptions<ObservabilityOptions>()
            .Bind(configuration.GetSection(ObservabilityOptions.SectionName))
            .PostConfigure(o =>
            {
                if (string.IsNullOrWhiteSpace(configuredServiceName))
                    o.ServiceName = defaultServiceName;
            })
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var opts = configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>()
            ?? new ObservabilityOptions();
        var serviceName = string.IsNullOrWhiteSpace(configuredServiceName)
            ? defaultServiceName
            : opts.ServiceName;

        services.AddSingleton<SensitiveDataScrubbingProcessor>();
        services.AddSingleton<SensitiveLogScrubbingProcessor>();

        services.AddOpenTelemetry()
            .ConfigureResource(rb => rb
                .AddService(serviceName)
                .AddAttributes([new KeyValuePair<string, object>("hemou.runtime.role", roleTag)]))
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new TraceIdRatioBasedSampler(opts.SampleRatio))
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource(ObservabilityConstants.ActivitySourceName)
                    .AddSource(ObservabilityConstants.NpgsqlActivitySourceName)
                    .AddSource(ObservabilityConstants.GenAiActivitySourceName)
                    .AddProcessor(sp => sp.GetRequiredService<SensitiveDataScrubbingProcessor>());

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
            })
            .WithLogging(logging =>
            {
                logging.AddProcessor(sp => sp.GetRequiredService<SensitiveLogScrubbingProcessor>());

                if (!string.IsNullOrWhiteSpace(opts.OtlpEndpoint))
                {
                    logging.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(opts.OtlpEndpoint));
                }

                if (opts.EnableConsoleExporter)
                {
                    logging.AddConsoleExporter();
                }
            });

        return services;
    }
}
