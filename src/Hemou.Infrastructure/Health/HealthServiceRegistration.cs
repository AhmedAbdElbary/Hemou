using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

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

        services.AddOptions<RuntimeOptions>()
            .Configure(options => options.Role = RuntimeOptions.ResolveRole(configuration))
            .ValidateOnStart();

        services.TryAddSingleton<IValidateOptions<RuntimeOptions>, RuntimeOptionsValidator>();

        services.AddScoped<SystemHealthService>();
        return services;
    }
}
