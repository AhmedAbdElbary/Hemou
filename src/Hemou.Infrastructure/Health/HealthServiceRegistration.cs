using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Health;

public static class HealthServiceRegistration
{
    public static IServiceCollection AddHemouHealth(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<HealthCheckOptions>()
            .Bind(configuration.GetSection(HealthCheckOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        RuntimeOptions.ResolveOrGetRegistered(services, configuration);

        services.AddScoped<SystemHealthService>();
        return services;
    }
}
