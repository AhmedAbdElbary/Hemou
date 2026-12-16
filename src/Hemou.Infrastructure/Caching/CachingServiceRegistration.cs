using Hemou.Application.Retrieval.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Caching;

public static class CachingServiceRegistration
{
    public static IServiceCollection AddHemouCaching(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<CachingOptions>()
            .Bind(configuration.GetSection(CachingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IRetrievalCache, AclAwareRetrievalCache>();
        return services;
    }
}
