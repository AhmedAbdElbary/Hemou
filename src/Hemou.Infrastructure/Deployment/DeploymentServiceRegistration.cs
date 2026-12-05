using Hemou.Infrastructure.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Deployment;

public static class DeploymentServiceRegistration
{
    public static IServiceCollection AddHemouDeployment(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var runtime = RuntimeOptions.FromConfiguration(configuration);

        services.AddOptions<RuntimeOptions>()
            .Configure(options => options.Role = RuntimeOptions.ResolveRole(configuration))
            .ValidateOnStart();

        services.TryAddSingleton<IValidateOptions<RuntimeOptions>, RuntimeOptionsValidator>();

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
        if (runtime.RunsWorker)
            services.AddHostedService(sp => sp.GetRequiredService<OpsMetrics>());

        return services;
    }
}
