using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Resilience;

public static class ResilienceServiceRegistration
{
    public static IServiceCollection AddHemouResilience(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ResilienceOptions>()
            .Bind(configuration.GetSection(ResilienceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<HemouResiliencePipelines>();
        return services;
    }
}
