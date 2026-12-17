using Hemou.Application.Common;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Hemou.Infrastructure.Backplane;

public static class BackplaneServiceRegistration
{
    public static IServiceCollection AddHemouBackplane(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var runtime = RuntimeOptions.ResolveOrGetRegistered(services, configuration);

        services.AddOptions<PostgresBackplaneOptions>()
            .Bind(configuration.GetSection(PostgresBackplaneOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton<BackplaneInstanceId>();
        services.TryAddScoped<IRetrievalCacheMutationTracker, ScopedRetrievalCacheMutationTracker>();
        services.TryAddScoped<IPostgresBackplaneNotifier, PostgresBackplaneNotifier>();
        services.TryAddSingleton<IRetrievalCacheEpochStore, PostgresRetrievalCacheEpochStore>();
        services.TryAddSingleton<PostgresBackplaneState>();
        services.TryAddSingleton<IPostgresBackplaneState>(sp => sp.GetRequiredService<PostgresBackplaneState>());
        var listenerAlreadyRegistered = services.Any(d => d.ServiceType == typeof(PostgresBackplaneListener));
        services.TryAddSingleton<PostgresBackplaneListener>();

        if (runtime.RunsApi && !listenerAlreadyRegistered)
        {
            services.AddHostedService(sp => sp.GetRequiredService<PostgresBackplaneListener>());
        }

        return services;
    }
}
