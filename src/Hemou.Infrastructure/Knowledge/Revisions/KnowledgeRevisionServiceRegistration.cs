using Hemou.Application.Knowledge.Revisions;
using Hemou.Domain.Knowledge.Revisions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Knowledge.Revisions;

public static class KnowledgeRevisionServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeRevisions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<RevisionOptions>()
            .Bind(configuration.GetSection(RevisionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IRevisionGroupRepository, EfRevisionGroupRepository>();
        services.AddScoped<IRevisionGroupingService, RevisionGroupingService>();

        return services;
    }
}
