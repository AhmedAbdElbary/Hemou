using Hemou.Infrastructure.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hemou.Infrastructure.Deployment;

public static class DeploymentServiceRegistration
{
    public static IServiceCollection AddHemouDeployment(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<DeploymentOptions>()
            .Bind(configuration.GetSection(DeploymentOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<TlsOptions>()
            .Bind(configuration.GetSection(TlsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHostedService<ProductionConfigStartupValidator>();

        services.TryAddSingleton<OpsMetrics>();
        services.AddHostedService(sp => sp.GetRequiredService<OpsMetrics>());

        return services;
    }
}
