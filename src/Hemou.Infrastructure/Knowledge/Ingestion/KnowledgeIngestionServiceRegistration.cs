using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public static class KnowledgeIngestionServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeIngestion(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var runtime = RuntimeOptions.ResolveOrGetRegistered(services, configuration);

        services.AddOptions<IngestionOptions>()
            .Bind(configuration.GetSection(IngestionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<IngestionOptions>, IngestionOptionsValidator>();

        services.AddScoped<IDocumentRepository, EfDocumentRepository>();
        services.AddScoped<IIngestionJobRepository, EfIngestionJobRepository>();

        services.AddSingleton<IIngestionSourceRegistry, ConfiguredIngestionSourceRegistry>();
        services.AddSingleton<IUploadSettingsProvider, ConfiguredUploadSettingsProvider>();
        services.AddSingleton<LocalFolderConnector>();
        services.AddSingleton<IKnowledgeSourceConnector>(sp => sp.GetRequiredService<LocalFolderConnector>());
        services.AddSingleton<IngestionWakeupChannel>();
        services.AddSingleton<IIngestionWakeupSignal>(sp => sp.GetRequiredService<IngestionWakeupChannel>());
        services.AddSingleton<IngestionWorkerStatus>();
        services.TryAddSingleton<OpsMetrics>();

        if (runtime.RunsWorker)
        {
            services.AddSingleton<IngestionWorker>();
            services.AddHostedService(sp => sp.GetRequiredService<IngestionWorker>());
        }

        return services;
    }
}
