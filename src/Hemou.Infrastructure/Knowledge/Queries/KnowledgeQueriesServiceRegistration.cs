using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Knowledge.Queries;

public static class KnowledgeQueriesServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeQueries(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<LibraryQueryOptions>()
            .Bind(configuration.GetSection(LibraryQueryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
