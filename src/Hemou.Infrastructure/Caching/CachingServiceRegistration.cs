using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Caching;

public static class CachingServiceRegistration
{
    public static IServiceCollection AddHemouCaching(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var role = RuntimeOptions.ResolveOrGetRegistered(services, configuration).Role;

        services.AddOptions<CachingOptions>()
            .Bind(configuration.GetSection(CachingOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                options => !options.RetrievalCacheEnabled || role == RuntimeRole.All,
                "Hemou:Caching:RetrievalCacheEnabled cannot be enabled when Hemou:Runtime:Role is set to split-role mode (Api or Worker) until cross-process cache invalidation (Work Item A2) is implemented.")
            .ValidateOnStart();

        if (role == RuntimeRole.All)
        {
            services.AddSingleton<IRetrievalCache, AclAwareRetrievalCache>();
            services.AddSingleton<IPostgresBackplaneChannelHandler, RetrievalCacheBackplaneHandler>();
        }

        return services;
    }
}
